package com.mcartable.net;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.ProtocolException;
import com.mcartable.protocol.SectionSnapshot;
import com.mcartable.textures.TextureLibrary;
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
	/** Where block textures come from; null sends none (viewers fall back to flat colours). */
	private volatile TextureLibrary textures;
	private volatile Exception startError;
	/** The last entities message sent, so unchanged lists are not resent and new viewers get it. Server thread. */
	private String lastEntities;

	/** Per-connection state, stored as the connection's attachment. */
	private static final class Session {
		final int id;
		volatile String client;
		/** True if the viewer's hello carried the right password. */
		volatile boolean canEdit;
		/** Block states and texture names this viewer already has. Server thread only. */
		final java.util.Set<String> sentStates = new java.util.HashSet<>();
		final java.util.Set<String> sentTextures = new java.util.HashSet<>();
		/** Latest pose from the viewer and when it arrived ({@link System#nanoTime()}); null until the first one. */
		volatile Protocol.Pose pose;
		volatile long poseNanos;

		Session(int id) {
			this.id = id;
		}
		/** True once the full snapshot has been sent; only then does the viewer get block updates. */
		volatile boolean ready;
		/** The block catalog goes once per connection. Server thread only. */
		boolean catalogSent;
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
			case Protocol.TEXTURES_REQUEST -> handleTexturesRequest(conn, session, msg);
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
				java.util.Set<String> states = new java.util.HashSet<>();
					sendAll(List.of(conn), buildFullState(states), states);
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

	/** Inventory icons: textures for blocks the viewer has not seen in the region yet. */
	private void handleTexturesRequest(WebSocket conn, Session session, JsonObject msg) {
		List<String> states;
		try {
			states = Protocol.parseTexturesRequest(msg);
		} catch (ProtocolException e) {
			conn.send(Protocol.error("bad textures_request: " + e.getMessage()));
			return;
		}
		serverThread.execute(() -> {
			String tex = texturesFor(session, new java.util.LinkedHashSet<>(states));
			if (tex != null && conn.isOpen()) {
				conn.send(tex);
			}
		});
	}

	public void setTextures(TextureLibrary library) {
		textures = library;
	}

	/** A block_textures message with what this viewer is missing for these states, or null. Server thread. */
	private String texturesFor(Session session, java.util.Set<String> states) {
		TextureLibrary library = textures;
		if (library == null || session == null) {
			return null;
		}
		java.util.Map<String, List<Protocol.FaceTexture>> blocks = new java.util.LinkedHashMap<>();
		java.util.Map<String, com.google.gson.JsonArray> models = new java.util.LinkedHashMap<>();
		java.util.Map<String, byte[]> pngs = new java.util.LinkedHashMap<>();
		for (String state : states) {
			if (!session.sentStates.add(state)) {
				continue;
			}
			TextureLibrary.Model model = library.model(state);
			if (model == null) {
				continue;
			}
			List<String> needed = new ArrayList<>();
			if (model.cube() != null) {
				for (TextureLibrary.Face f : model.cube()) needed.add(f.texture());
			} else {
				for (TextureLibrary.Element e : model.elements()) {
					for (TextureLibrary.ElementFace f : e.faces().values()) needed.add(f.texture());
				}
			}
			boolean ok = true;
			for (String texture : needed) {
				if (session.sentTextures.contains(texture) || pngs.containsKey(texture)) {
					continue;
				}
				byte[] png = library.png(texture);
				if (png == null) {
					ok = false;
					break;
				}
				pngs.put(texture, png);
			}
			if (!ok) {
				continue;
			}
			if (model.cube() != null) {
				List<Protocol.FaceTexture> list = new ArrayList<>(6);
				for (TextureLibrary.Face f : model.cube()) {
					list.add(new Protocol.FaceTexture(f.texture(), f.rotation(), f.tint()));
				}
				blocks.put(state, list);
			} else {
				models.put(state, TextureLibrary.toJson(model.elements()));
			}
		}
		if (blocks.isEmpty() && models.isEmpty()) {
			return null;
		}
		session.sentTextures.addAll(pngs.keySet());
		return Protocol.blockTextures(blocks, models, pngs);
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
	private List<String> buildFullState(java.util.Set<String> states) {
		Region region = source.region();
		List<Region.SectionPos> sections = region.sections();
		List<String> out = new ArrayList<>(sections.size() + 1);
		out.add(Protocol.regionInfo(new Protocol.RegionInfo(source.dimension(), region, minecraftVersion, sections.size())));
		for (Region.SectionPos pos : sections) {
			SectionSnapshot snapshot = SectionSnapshot.encode(region, pos, source);
			states.addAll(snapshot.palette());
			out.add(Protocol.sectionSnapshot(snapshot));
		}
		return out;
	}

	private void sendAll(List<WebSocket> targets, List<String> messages, java.util.Set<String> states) {
		for (WebSocket conn : targets) {
			if (!conn.isOpen()) {
				continue;
			}
			Session s = conn.getAttachment();
			String tex = texturesFor(s, states);
			if (tex != null) {
				conn.send(tex);
			}
			messages.forEach(conn::send);
			if (lastEntities != null) {
				conn.send(lastEntities);
			}
			if (!s.catalogSent) {
				s.catalogSent = true;
				List<Protocol.CatalogTab> catalog = source.catalog();
				if (!catalog.isEmpty()) {
					conn.send(Protocol.blockCatalog(catalog));
				}
			}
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
		java.util.Set<String> states = new java.util.HashSet<>();
		changes.forEach(c -> states.add(c.state()));
		for (WebSocket conn : viewers) {
			String tex = texturesFor(conn.getAttachment(), states);
			if (tex != null) {
				conn.send(tex);
			}
			conn.send(message);
		}
	}

	/**
	 * Sends the players near the region to every viewer that has its snapshot, unless the list is the same
	 * as last time. Call on the server thread.
	 */
	public void broadcastEntities(List<Protocol.PlayerInfo> players) {
		String message = Protocol.entities(players);
		if (message.equals(lastEntities)) {
			return;
		}
		lastEntities = message;
		for (WebSocket conn : readyViewers()) {
			conn.send(message);
		}
	}

	/** Resends region info and all sections to every viewer, e.g. after the region moved. Call on the server thread. */
	public void resendFullState() {
		List<WebSocket> viewers = readyViewers();
		if (!viewers.isEmpty()) {
			java.util.Set<String> states = new java.util.HashSet<>();
			sendAll(viewers, buildFullState(states), states);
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
