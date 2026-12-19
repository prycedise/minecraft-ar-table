package com.mcartable.net;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.ProtocolException;
import com.mcartable.protocol.SectionSnapshot;
import com.mcartable.region.Region;
import org.java_websocket.WebSocket;
import org.java_websocket.framing.CloseFrame;
import org.java_websocket.handshake.ClientHandshake;
import org.java_websocket.server.WebSocketServer;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

import java.net.InetSocketAddress;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.Executor;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * WebSocket server that streams a region to viewers. Independent of Minecraft classes:
 * world access goes through {@link RegionSource} on {@code serverThread}.
 * <p>
 * Session: viewer sends {@code hello}; server answers {@code hello}, then (on the server thread)
 * {@code region_info} and one {@code section_snapshot} per section, then streams {@code block_update}.
 */
public class StreamServer extends WebSocketServer {
	private static final Logger LOGGER = LoggerFactory.getLogger("artable");

	private final Executor serverThread;
	private final RegionSource source;
	private final String serverName;
	private final String minecraftVersion;
	private final CountDownLatch started = new CountDownLatch(1);
	private final AtomicInteger nextViewerId = new AtomicInteger(1);
	/** Viewer password for edits; empty means nobody may edit. */
	private volatile String viewerToken = "";
	private volatile Exception startError;

	/** Per-connection state, stored as the connection's attachment. */
	private static final class Session {
		final int id;
		volatile String client;
		/** True if the viewer's hello carried the right password. */
		volatile boolean canEdit;
		/** Latest pose from the viewer and when it arrived ({@link System#nanoTime()}); null until the first one. */
		volatile Protocol.Pose pose;
		volatile long poseNanos;

		Session(int id) {
			this.id = id;
		}
		/** True once the full snapshot has been sent; only then does the viewer get block updates. */
		volatile boolean ready;
	}

	public StreamServer(InetSocketAddress address, Executor serverThread, RegionSource source,
			String serverName, String minecraftVersion) {
		super(address);
		this.serverThread = serverThread;
		this.source = source;
		this.serverName = serverName;
		this.minecraftVersion = minecraftVersion;
		setReuseAddr(true);
		setTcpNoDelay(true);
	}

	/** Starts the server and waits until it is listening. Throws if binding fails. */
	public void startAndWait(long timeoutMs) throws Exception {
		start();
		if (!started.await(timeoutMs, TimeUnit.MILLISECONDS)) {
			throw new IllegalStateException("WebSocket server did not start within " + timeoutMs + " ms");
		}
		if (startError != null) {
			throw startError;
		}
	}

	@Override
	public void onStart() {
		LOGGER.info("Viewer WebSocket server listening on ws://{}:{}", getAddress().getHostString(), getPort());
		started.countDown();
	}

	@Override
	public void onOpen(WebSocket conn, ClientHandshake handshake) {
		conn.setAttachment(new Session(nextViewerId.getAndIncrement()));
		LOGGER.info("Viewer connected from {}", conn.getRemoteSocketAddress());
	}

	@Override
	public void onClose(WebSocket conn, int code, String reason, boolean remote) {
		Session s = conn.getAttachment();
		LOGGER.info("Viewer {} disconnected ({} {})", s != null && s.client != null ? s.client : conn.getRemoteSocketAddress(), code, reason);
	}

	@Override
	public void onError(WebSocket conn, Exception ex) {
		if (conn == null) {
			// server-level error, e.g. port already in use
			LOGGER.error("Viewer WebSocket server error", ex);
			if (started.getCount() > 0) {
				startError = ex;
				started.countDown();
			}
		} else {
			LOGGER.warn("Viewer connection error ({})", conn.getRemoteSocketAddress(), ex);
		}
	}

	@Override
	public void onMessage(WebSocket conn, String text) {
		Session session = conn.getAttachment();
		JsonObject msg;
		String type;
		try {
			msg = Protocol.parse(text);
			type = Protocol.type(msg);
		} catch (ProtocolException e) {
			conn.send(Protocol.error("bad message: " + e.getMessage()));
			return;
		}

		if (session.client == null) {
			if (!Protocol.HELLO.equals(type)) {
				conn.send(Protocol.error("first message must be hello"));
				conn.close(CloseFrame.POLICY_VALIDATION, "expected hello");
				return;
			}
			handleHello(conn, session, msg);
			return;
		}

		switch (type) {
			case Protocol.POSE -> {
				try {
					session.pose = Protocol.parsePose(msg);
					session.poseNanos = System.nanoTime();
				} catch (ProtocolException e) {
					conn.send(Protocol.error("bad pose: " + e.getMessage()));
				}
			}
			case Protocol.EDIT -> handleEdit(conn, session, msg);
			case Protocol.HELLO -> conn.send(Protocol.error("already said hello"));
			default -> conn.send(Protocol.error("unknown message type '" + type + "'"));
		}
	}

	private void handleHello(WebSocket conn, Session session, JsonObject msg) {
		Protocol.ClientHello hello;
		try {
			hello = Protocol.parseClientHello(msg);
		} catch (ProtocolException e) {
			conn.send(Protocol.error("bad hello: " + e.getMessage()));
			conn.close(CloseFrame.POLICY_VALIDATION, "bad hello");
			return;
		}
		if (hello.protocol() != Protocol.VERSION) {
			conn.send(Protocol.error("protocol version " + hello.protocol() + " not supported, server speaks " + Protocol.VERSION));
			conn.close(CloseFrame.POLICY_VALIDATION, "protocol version mismatch");
			return;
		}
		session.client = hello.client();
		session.canEdit = !viewerToken.isEmpty() && constantTimeEquals(viewerToken, hello.token());
		LOGGER.info("Viewer '{}' said hello from {}{}", hello.client(), conn.getRemoteSocketAddress(),
				session.canEdit ? " (may edit)" : hello.token().isEmpty() ? "" : " (wrong password, watch only)");
		conn.send(Protocol.serverHello(serverName, minecraftVersion));
		serverThread.execute(() -> {
			if (conn.isOpen()) {
				sendAll(List.of(conn), buildFullState());
			}
		});
	}

	private void handleEdit(WebSocket conn, Session session, JsonObject msg) {
		if (!session.canEdit) {
			conn.send(Protocol.error(viewerToken.isEmpty()
					? "editing is off: set viewerToken in config/artable.json"
					: "editing needs the viewer password"));
			return;
		}
		Protocol.Edit edit;
		try {
			edit = Protocol.parseEdit(msg);
		} catch (ProtocolException e) {
			conn.send(Protocol.error("bad edit: " + e.getMessage()));
			return;
		}
		serverThread.execute(() -> {
			String problem = source.applyEdit(edit);
			if (problem != null && conn.isOpen()) {
				conn.send(Protocol.error("edit refused: " + problem));
			}
		});
	}

	/** Sets the viewer password; viewers that send it in their hello may edit. Empty turns editing off. */
	public void setViewerToken(String token) {
		viewerToken = token == null ? "" : token;
	}

	private static boolean constantTimeEquals(String a, String b) {
		return java.security.MessageDigest.isEqual(a.getBytes(java.nio.charset.StandardCharsets.UTF_8),
				b.getBytes(java.nio.charset.StandardCharsets.UTF_8));
	}

	/** Region info plus every section. Must run on the server thread. */
	private List<String> buildFullState() {
		Region region = source.region();
		List<Region.SectionPos> sections = region.sections();
		List<String> out = new ArrayList<>(sections.size() + 1);
		out.add(Protocol.regionInfo(new Protocol.RegionInfo(source.dimension(), region, minecraftVersion, sections.size())));
		for (Region.SectionPos pos : sections) {
			out.add(Protocol.sectionSnapshot(SectionSnapshot.encode(region, pos, source)));
		}
		return out;
	}

	private void sendAll(List<WebSocket> targets, List<String> messages) {
		for (WebSocket conn : targets) {
			if (!conn.isOpen()) {
				continue;
			}
			messages.forEach(conn::send);
			Session s = conn.getAttachment();
			s.ready = true;
		}
	}

	private List<WebSocket> readyViewers() {
		List<WebSocket> out = new ArrayList<>();
		for (WebSocket conn : getConnections()) {
			Session s = conn.getAttachment();
			if (s != null && s.ready && conn.isOpen()) {
				out.add(conn);
			}
		}
		return out;
	}

	/** Sends block changes to every viewer that has its snapshot. Call on the server thread. */
	public void broadcastBlockUpdates(List<Protocol.BlockChange> changes) {
		if (changes.isEmpty()) {
			return;
		}
		List<WebSocket> viewers = readyViewers();
		if (viewers.isEmpty()) {
			return;
		}
		String message = Protocol.blockUpdate(changes);
		viewers.forEach(conn -> conn.send(message));
	}

	/** Resends region info and all sections to every viewer, e.g. after the region moved. Call on the server thread. */
	public void resendFullState() {
		List<WebSocket> viewers = readyViewers();
		if (!viewers.isEmpty()) {
			sendAll(viewers, buildFullState());
		}
	}

	/** A viewer's latest pose. {@code id} is unique for the life of the server; {@code ageMillis} is how old the pose is. */
	public record ViewerPose(int id, String client, Protocol.Pose pose, long ageMillis) {}

	/** The latest pose of every open viewer that has sent one. Safe to call from any thread. */
	public List<ViewerPose> viewerPoses() {
		long now = System.nanoTime();
		List<ViewerPose> out = new ArrayList<>();
		for (WebSocket conn : getConnections()) {
			Session s = conn.getAttachment();
			if (s == null || !conn.isOpen()) {
				continue;
			}
			Protocol.Pose pose = s.pose;
			if (pose != null) {
				out.add(new ViewerPose(s.id, s.client, pose, (now - s.poseNanos) / 1_000_000));
			}
		}
		return out;
	}

	public int viewerCount() {
		return readyViewers().size();
	}
}
