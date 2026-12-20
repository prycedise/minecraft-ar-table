package com.mcartable.net;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.ProtocolException;
import com.mcartable.protocol.SectionSnapshot;
import com.mcartable.textures.TextureLibrary;
import com.mcartable.region.Region;
import com.mcartable.region.RegionLimits;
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
	/** What areas viewers may ask for; null until the game sets it (then requests are refused). */
	private volatile RegionLimits limits;
	/** More changes than this for one viewer in one batch are sent as a full resnapshot instead. */
	private static final int MAX_UPDATES_PER_BATCH = 4096;

	/** Per-connection state, stored as the connection's attachment. */
	private static final class Session {
		final int id;
		volatile String client;
		/** This viewer's own area; null while it uses the server's default. */
		volatile Region region;
		/** The last entities message sent to this viewer (null: send the next one). Server thread only. */
		String lastEntities;
		/** The last player_list sent. Server thread only. */
		String lastPlayerList;
		/** The player this viewer follows (UUID), always sent to it wherever they are; null for none. */
		volatile String follow;
		/** The floating head's look this viewer picked, or null for the server's default. */
		volatile String head;
		/** True if the viewer's hello carried the right password. */
		volatile boolean canEdit;
		/** The password the viewer sent, checked again if the server's password changes. */
		volatile String token = "";
		/** Block states and texture names this viewer already has. Server thread only. */
		final java.util.Set<String> sentStates = new java.util.HashSet<>();
		final java.util.Set<String> sentTextures = new java.util.HashSet<>();
		/** Entity models (look keys) this viewer has. */
		final java.util.Set<String> sentLooks = new java.util.HashSet<>();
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
		/** True once the viewer has been sent an area, so its chunks are kept loaded. Server thread only. */
		boolean watching;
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
		if (s != null && s.client != null) {
			serverThread.execute(this::updateWatched); // let its area's chunks unload
		}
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
			case Protocol.REGION_REQUEST -> handleRegionRequest(conn, session, msg);
			case Protocol.FOLLOW -> {
				try {
					session.follow = Protocol.parseFollow(msg); // the next entities message includes them
				} catch (ProtocolException e) {
					conn.send(Protocol.error("bad follow: " + e.getMessage()));
				}
			}
			case Protocol.HEAD -> {
				try {
					session.head = Protocol.parseHead(msg); // the floating head changes on the next tick
				} catch (ProtocolException e) {
					conn.send(Protocol.error("bad head: " + e.getMessage()));
				}
			}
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
		session.token = hello.token();
		session.canEdit = !viewerToken.isEmpty() && constantTimeEquals(viewerToken, hello.token());
		LOGGER.info("Viewer '{}' said hello from {}{}", hello.client(), conn.getRemoteSocketAddress(),
				session.canEdit ? " (may edit)" : hello.token().isEmpty() ? "" : " (wrong password, watch only)");
		conn.send(Protocol.serverHello(serverName, minecraftVersion));
		if (hello.region() != null && session.canEdit) {
			// where this viewer was last time; silently the default if it is no longer allowed
			RegionLimits.Checked checked = check(hello.region());
			if (checked.region() != null) {
				session.region = checked.region();
			}
		}
		serverThread.execute(() -> {
			if (conn.isOpen()) {
				sendFullState(conn);
			}
		});
	}

	/** A viewer moving or resizing its own area (needs the viewer password, like edits). */
	private void handleRegionRequest(WebSocket conn, Session session, JsonObject msg) {
		if (!session.canEdit) {
			conn.send(Protocol.error(viewerToken.isEmpty()
					? "moving the area is off: set a viewer password in game (/artable password set)"
					: "moving the area needs the viewer password"));
			return;
		}
		Region wanted;
		try {
			wanted = Protocol.parseRegionRequest(msg);
		} catch (ProtocolException e) {
			conn.send(Protocol.error("bad region_request: " + e.getMessage()));
			return;
		}
		Region region = null;
		if (wanted != null) {
			RegionLimits.Checked checked = check(wanted);
			if (checked.region() == null) {
				conn.send(Protocol.error("area refused: " + checked.problem()));
				return;
			}
			region = checked.region();
		}
		Region chosen = region;
		boolean keep = Protocol.regionRequestKeeps(msg);
		serverThread.execute(() -> {
			Region before = session.ready ? regionOf(session) : null;
			session.region = chosen;
			if (!conn.isOpen()) {
				return;
			}
			if (keep && before != null) {
				sendChangedSections(conn, before);
			} else {
				sendFullState(conn);
			}
		});
	}

	/**
	 * After a move that keeps what the viewer has: region info marked {@code keep}, then only the sections of
	 * the new area that may differ from what the viewer holds, i.e. all but those wholly inside both the old
	 * and the new area. Server thread.
	 */
	private void sendChangedSections(WebSocket conn, Region before) {
		Session s = conn.getAttachment();
		updateWatched();
		Region region = regionOf(s);
		java.util.Set<String> states = new java.util.HashSet<>();
		List<String> snapshots = new ArrayList<>();
		for (Region.SectionPos pos : region.sections()) {
			if (before.containsSection(pos) && region.containsSection(pos)) {
				continue;
			}
			SectionSnapshot snapshot = SectionSnapshot.encode(region, pos, source);
			states.addAll(snapshot.palette());
			snapshots.add(Protocol.sectionSnapshot(snapshot));
		}
		RegionLimits l = limits;
		Protocol.Area area = s.canEdit && l != null ? new Protocol.Area(s.region != null, l.maxWidth(), l.maxHeight()) : null;
		String tex = texturesFor(s, states);
		if (tex != null) {
			conn.send(tex);
		}
		conn.send(Protocol.regionInfo(new Protocol.RegionInfo(source.dimension(), region, minecraftVersion, snapshots.size(), area, true)));
		snapshots.forEach(conn::send);
	}

	private RegionLimits.Checked check(Region wanted) {
		RegionLimits l = limits;
		return l == null ? new RegionLimits.Checked(null, "the server is not ready") : l.check(wanted);
	}

	/** Sets what areas viewers may ask for. */
	public void setRegionLimits(RegionLimits limits) {
		this.limits = limits;
	}

	private Region regionOf(Session s) {
		Region r = s.region;
		return r != null ? r : source.region();
	}

	private void handleEdit(WebSocket conn, Session session, JsonObject msg) {
		if (!session.canEdit) {
			conn.send(Protocol.error(viewerToken.isEmpty()
					? "editing is off: set a viewer password in game (/artable password set)"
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
			String problem = source.applyEdit(edit, regionOf(session));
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

	/** Where block and item textures come from, or null. */
	public TextureLibrary textures() {
		return textures;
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

	/**
	 * Changes the password while viewers are connected: each one is checked again with the password it sent.
	 * One that loses editing goes back to the default area; any whose rights change gets its area again (so
	 * it knows whether it may move it). Server thread.
	 */
	public void changeViewerToken(String token) {
		setViewerToken(token);
		for (WebSocket conn : readyViewers()) {
			Session s = conn.getAttachment();
			boolean now = !viewerToken.isEmpty() && constantTimeEquals(viewerToken, s.token);
			if (now == s.canEdit) {
				continue;
			}
			s.canEdit = now;
			if (!now) {
				s.region = null;
				s.follow = null;
			}
			LOGGER.info("Viewer '{}' {} after the password changed", s.client, now ? "may now edit" : "can only watch");
			sendFullState(conn);
		}
	}

	private static boolean constantTimeEquals(String a, String b) {
		return java.security.MessageDigest.isEqual(a.getBytes(java.nio.charset.StandardCharsets.UTF_8),
				b.getBytes(java.nio.charset.StandardCharsets.UTF_8));
	}

	/** Region info plus every section of {@code region}. Must run on the server thread. */
	private List<String> buildFullState(Session s, Region region, java.util.Set<String> states) {
		List<Region.SectionPos> sections = region.sections();
		List<String> out = new ArrayList<>(sections.size() + 1);
		RegionLimits l = limits;
		Protocol.Area area = s.canEdit && l != null ? new Protocol.Area(s.region != null, l.maxWidth(), l.maxHeight()) : null;
		out.add(Protocol.regionInfo(new Protocol.RegionInfo(source.dimension(), region, minecraftVersion, sections.size(), area)));
		for (Region.SectionPos pos : sections) {
			SectionSnapshot snapshot = SectionSnapshot.encode(region, pos, source);
			states.addAll(snapshot.palette());
			out.add(Protocol.sectionSnapshot(snapshot));
		}
		return out;
	}

	/** Sends region info and every section of the viewer's area, then marks it ready. Server thread. */
	private void sendFullState(WebSocket conn) {
		Session s = conn.getAttachment();
		s.watching = true;
		updateWatched(); // so the area's chunks start loading
		java.util.Set<String> states = new java.util.HashSet<>();
		List<String> messages = buildFullState(s, regionOf(s), states);
		String tex = texturesFor(s, states);
		if (tex != null) {
			conn.send(tex);
		}
		messages.forEach(conn::send);
		s.lastEntities = null; // the next players message goes out even if it looks the same
		if (!s.catalogSent) {
			s.catalogSent = true;
			List<Protocol.CatalogTab> catalog = source.catalog();
			if (!catalog.isEmpty()) {
				conn.send(Protocol.blockCatalog(catalog));
			}
		}
		s.ready = true;
	}

	/** The areas viewers are looking at, without repeats; told to the source when they change. Server thread. */
	private void updateWatched() {
		java.util.LinkedHashSet<Region> regions = new java.util.LinkedHashSet<>();
		for (WebSocket conn : getConnections()) {
			Session s = conn.getAttachment();
			if (s != null && s.watching && conn.isOpen()) {
				regions.add(regionOf(s));
			}
		}
		List<Region> list = List.copyOf(regions);
		if (!list.equals(watched)) {
			watched = list;
			source.watchedRegionsChanged(list);
		}
	}

	private List<Region> watched = List.of();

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

	/** Sends each viewer the block changes inside its own area. Call on the server thread. */
	public void broadcastBlockUpdates(List<Protocol.BlockChange> changes) {
		if (changes.isEmpty()) {
			return;
		}
		for (WebSocket conn : readyViewers()) {
			Session s = conn.getAttachment();
			Region region = regionOf(s);
			List<Protocol.BlockChange> mine = new ArrayList<>();
			for (Protocol.BlockChange c : changes) {
				if (region.contains(c.x(), c.y(), c.z())) {
					mine.add(c);
				}
			}
			if (mine.isEmpty()) {
				continue;
			}
			if (mine.size() > MAX_UPDATES_PER_BATCH) {
				sendFullState(conn);
				continue;
			}
			java.util.Set<String> states = new java.util.HashSet<>();
			mine.forEach(c -> states.add(c.state()));
			String tex = texturesFor(s, states);
			if (tex != null) {
				conn.send(tex);
			}
			conn.send(Protocol.blockUpdate(mine));
		}
	}

	/**
	 * Sends each viewer the players within {@code margin} blocks of its area, unless that list is the same as
	 * last time. {@code players} are all candidates in the streamed level. Call on the server thread.
	 */
	public void broadcastEntities(List<Protocol.PlayerInfo> players, int margin) {
		broadcastEntities(players, List.of(), margin, null, Integer.MAX_VALUE);
	}

	/**
	 * Sends each viewer the players and other entities within {@code margin} blocks of its area (at most
	 * {@code maxMobs} of the others), unless that is the same as last time. The models and textures they need
	 * that the viewer does not have yet go first, from {@code looks} (may be null). Server thread.
	 */
	public void broadcastEntities(List<Protocol.PlayerInfo> players, List<Protocol.MobInfo> mobs, int margin,
			com.mcartable.entities.EntityLooks looks, int maxMobs) {
		for (WebSocket conn : readyViewers()) {
			Session s = conn.getAttachment();
			Region region = regionOf(s);
			List<Protocol.PlayerInfo> near = new ArrayList<>();
			for (Protocol.PlayerInfo p : players) {
				if (region.near(p.x(), p.y(), p.z(), margin) || p.id().equals(s.follow)) {
					near.add(p);
				}
			}
			List<Protocol.MobInfo> nearMobs = new ArrayList<>();
			for (Protocol.MobInfo m : mobs) {
				if (nearMobs.size() < maxMobs && region.near(m.x(), m.y(), m.z(), margin)) {
					nearMobs.add(m);
				}
			}
			nearMobs = sendMobAssets(conn, s, near, nearMobs, looks);
			// a skin that could not be sent: a plain figure
			List<Protocol.PlayerInfo> nearPlayers = new ArrayList<>(near.size());
			for (Protocol.PlayerInfo p : near) {
				nearPlayers.add(p.look() == null || s.sentLooks.contains(p.look()) ? p : p.withLook(null));
			}
			String message = Protocol.entities(nearPlayers, nearMobs);
			if (!message.equals(s.lastEntities)) {
				s.lastEntities = message;
				conn.send(message);
			}
		}
	}

	/** Sends every viewer the server's players for its follow list, when it changed. Server thread. */
	public void broadcastPlayerList(List<Protocol.ListedPlayer> players) {
		String message = Protocol.playerList(players);
		for (WebSocket conn : readyViewers()) {
			Session s = conn.getAttachment();
			if (!message.equals(s.lastPlayerList)) {
				s.lastPlayerList = message;
				conn.send(message);
			}
		}
	}

	/**
	 * Sends what these entities need that the viewer lacks: block textures for dropped blocks, and models and
	 * item textures in one {@code entity_models}. Returns the entities, with looks and items dropped where
	 * nothing could be sent (the viewer then draws a box). Server thread.
	 */
	private List<Protocol.MobInfo> sendMobAssets(WebSocket conn, Session s, List<Protocol.PlayerInfo> players,
			List<Protocol.MobInfo> mobs, com.mcartable.entities.EntityLooks looks) {
		java.util.Set<String> states = new java.util.HashSet<>();
		java.util.Map<String, com.google.gson.JsonObject> models = new java.util.LinkedHashMap<>();
		java.util.Map<String, byte[]> pngs = new java.util.LinkedHashMap<>();
		TextureLibrary library = textures;
		for (Protocol.PlayerInfo p : players) {
			addLook(p.look(), s, looks, models, pngs);
		}
		List<Protocol.MobInfo> out = new ArrayList<>(mobs.size());
		for (Protocol.MobInfo m : mobs) {
			String look = addLook(m.look(), s, looks, models, pngs);
			String item = m.item();
			if (item != null && !s.sentTextures.contains(item) && !pngs.containsKey(item)) {
				byte[] png = library == null ? null : library.png(item);
				if (png == null) {
					item = null;
				} else {
					pngs.put(item, png);
				}
			}
			if (m.block() != null) {
				states.add(m.block());
			}
			out.add(look == m.look() && item == m.item() ? m : new Protocol.MobInfo(m.id(), m.type(), m.x(), m.y(), m.z(),
					m.yaw(), m.headYaw(), m.pitch(), m.width(), m.height(), look, m.scale(), m.block(), item));
		}
		String tex = texturesFor(s, states);
		if (tex != null) {
			conn.send(tex);
		}
		if (!models.isEmpty() || !pngs.isEmpty()) {
			s.sentLooks.addAll(models.keySet());
			s.sentTextures.addAll(pngs.keySet());
			conn.send(Protocol.entityModels(models, pngs));
		}
		return out;
	}

	/**
	 * Queues a look's model and the textures the viewer lacks, unless it has them. Returns the look, or null
	 * if there is no model for it.
	 */
	private static String addLook(String look, Session s, com.mcartable.entities.EntityLooks looks,
			java.util.Map<String, com.google.gson.JsonObject> models, java.util.Map<String, byte[]> pngs) {
		if (look == null || s.sentLooks.contains(look) || models.containsKey(look)) {
			return look;
		}
		com.mcartable.entities.EntityLooks.Encoded encoded = looks == null ? null : looks.model(look);
		if (encoded == null) {
			return null;
		}
		models.put(look, encoded.model());
		encoded.textures().forEach((name, png) -> {
			if (!s.sentTextures.contains(name)) {
				pngs.put(name, png);
			}
		});
		return look;
	}

	/**
	 * Resends the sections in chunk column (cx, cz) to the viewers whose area reaches into it, e.g. once a
	 * chunk that was not loaded at snapshot time has loaded. Call on the server thread.
	 */
	public void resendChunk(int cx, int cz) {
		for (WebSocket conn : readyViewers()) {
			Session s = conn.getAttachment();
			Region region = regionOf(s);
			if (!region.touchesChunk(cx, cz)) {
				continue;
			}
			java.util.Set<String> states = new java.util.HashSet<>();
			List<String> messages = new ArrayList<>();
			for (Region.SectionPos pos : region.sections()) {
				if (pos.x() == cx && pos.z() == cz) {
					SectionSnapshot snapshot = SectionSnapshot.encode(region, pos, source);
					states.addAll(snapshot.palette());
					messages.add(Protocol.sectionSnapshot(snapshot));
				}
			}
			String tex = texturesFor(s, states);
			if (tex != null) {
				conn.send(tex);
			}
			messages.forEach(conn::send);
		}
	}

	/** Resends region info and all sections to every viewer, e.g. after the default area moved. Server thread. */
	public void resendFullState() {
		for (WebSocket conn : readyViewers()) {
			sendFullState(conn);
		}
	}

	/**
	 * A viewer's latest pose. {@code id} is unique for the life of the server; {@code ageMillis} is how old
	 * the pose is; {@code region} is the area the viewer is looking at.
	 */
	public record ViewerPose(int id, String client, Protocol.Pose pose, long ageMillis, Region region, String head) {
		public ViewerPose(int id, String client, Protocol.Pose pose, long ageMillis, Region region) {
			this(id, client, pose, ageMillis, region, null);
		}
	}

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
				out.add(new ViewerPose(s.id, s.client, pose, (now - s.poseNanos) / 1_000_000, regionOf(s), s.head));
			}
		}
		return out;
	}

	public int viewerCount() {
		return readyViewers().size();
	}
}
