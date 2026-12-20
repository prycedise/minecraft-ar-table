package com.mcartable.protocol;

import com.google.gson.Gson;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParseException;
import com.google.gson.JsonParser;
import com.mcartable.region.Region;

import java.util.ArrayList;
import java.util.List;

/**
 * Encoding and decoding of protocol v0 JSON text frames. See {@code docs/protocol.md}.
 * Pure Java (Gson only) so the same code serves the mod, the test client and unit tests.
 */
public final class Protocol {
	public static final int VERSION = 0;

	public static final String HELLO = "hello";
	public static final String REGION_INFO = "region_info";
	public static final String SECTION_SNAPSHOT = "section_snapshot";
	public static final String BLOCK_UPDATE = "block_update";
	public static final String ERROR = "error";
	public static final String POSE = "pose";
	public static final String EDIT = "edit";
	public static final String BLOCK_TEXTURES = "block_textures";
	public static final String ENTITIES = "entities";
	public static final String BLOCK_CATALOG = "block_catalog";
	public static final String TEXTURES_REQUEST = "textures_request";
	/** Most states one textures_request may ask for. */
	public static final int MAX_TEXTURE_REQUEST = 512;

	/** A block the viewer can place from its inventory: its default state and display name. */
	public record CatalogEntry(String state, String name) {}

	/** One inventory tab (like the creative tabs): its name and blocks in order. */
	public record CatalogTab(String name, List<CatalogEntry> blocks) {}

	private static final Gson GSON = new Gson();

	private Protocol() {}

	/**
	 * {@code token} is the viewer password; empty when the viewer sent none (it can then only watch).
	 * {@code region} (may be null) is the area the viewer would like to start with, e.g. where it was last time.
	 */
	public record ClientHello(int protocol, String client, String token, Region region) {
		public ClientHello(int protocol, String client, String token) {
			this(protocol, client, token, null);
		}
	}

	public static final String REGION_REQUEST = "region_request";
	public static final String FOLLOW = "follow";
	public static final String PLAYER_LIST = "player_list";

	/** A player anywhere on the server, for the viewer's follow list. Position in world coordinates. */
	public record ListedPlayer(String id, String name, String dimension, double x, double y, double z) {}

	/** Every player on the server (not spectators), positions to the whole block. */
	public static String playerList(List<ListedPlayer> players) {
		JsonObject o = message(PLAYER_LIST);
		JsonArray arr = new JsonArray();
		for (ListedPlayer p : players) {
			JsonObject e = new JsonObject();
			e.addProperty("id", p.id());
			e.addProperty("name", p.name());
			e.addProperty("dimension", p.dimension());
			JsonObject position = new JsonObject();
			position.addProperty("x", Math.round(p.x()));
			position.addProperty("y", Math.round(p.y()));
			position.addProperty("z", Math.round(p.z()));
			e.add("position", position);
			arr.add(e);
		}
		o.add("players", arr);
		return GSON.toJson(o);
	}

	public static List<ListedPlayer> parsePlayerList(JsonObject o) throws ProtocolException {
		expectType(o, PLAYER_LIST);
		List<ListedPlayer> out = new ArrayList<>();
		for (JsonElement el : o.getAsJsonArray("players")) {
			JsonObject p = el.getAsJsonObject();
			JsonObject v = p.getAsJsonObject("position");
			out.add(new ListedPlayer(string(p, "id"), string(p, "name"), string(p, "dimension"),
					number(v, "x"), number(v, "y"), number(v, "z")));
		}
		return out;
	}

	/** The viewer follows a player (UUID), or stops with null: that player is then always in its entities. */
	public static String follow(String player) {
		JsonObject o = message(FOLLOW);
		if (player != null) {
			o.addProperty("player", player);
		}
		return GSON.toJson(o);
	}

	/** The followed player's UUID, or null to stop. */
	public static String parseFollow(JsonObject o) throws ProtocolException {
		expectType(o, FOLLOW);
		JsonElement p = o.get("player");
		if (p == null || p.isJsonNull()) {
			return null;
		}
		if (!p.isJsonPrimitive() || p.getAsString().length() > 64) {
			throw new ProtocolException("'player' must be a player id");
		}
		return p.getAsString();
	}

	public static final String HEAD = "head";
	/** The looks a viewer can pick for its floating head. */
	public static final List<String> HEAD_STYLES = List.of("steve", "alex", "headset", "camera");

	public static String head(String style) {
		JsonObject o = message(HEAD);
		if (style != null) {
			o.addProperty("style", style);
		}
		return GSON.toJson(o);
	}

	/** The head style the viewer picked (one of {@link #HEAD_STYLES}), or null for the server's default. */
	public static String parseHead(JsonObject o) throws ProtocolException {
		expectType(o, HEAD);
		JsonElement s = o.get("style");
		if (s == null || s.isJsonNull()) {
			return null;
		}
		if (!s.isJsonPrimitive() || !HEAD_STYLES.contains(s.getAsString())) {
			throw new ProtocolException("'style' must be one of " + HEAD_STYLES);
		}
		return s.getAsString();
	}

	public static final String BREAK = "break";
	public static final String PLACE = "place";

	/**
	 * A block edit from a viewer. {@code state} is only used by {@code place} (null for {@code break}).
	 * {@code placement} (place only, may be null) says how the user placed it, so the server can orient the
	 * block the way the game would.
	 */
	public record Edit(String action, int x, int y, int z, String state, Placement placement) {
		public Edit(String action, int x, int y, int z, String state) {
			this(action, x, y, z, state, null);
		}
	}

	/** Face names in the game's order: down, up, north, south, west, east. */
	public static final List<String> FACES = List.of("down", "up", "north", "south", "west", "east");

	/**
	 * How a place was aimed: {@code face} is the side of the pointed-at block the new one goes against
	 * (the new block is at the edit position, one step out from that face). {@code hitX/Y/Z} is where the
	 * pointer touched that face, in world coordinates (NaN if not sent). {@code yaw} and {@code pitch} are
	 * the pointing direction as Minecraft angles.
	 */
	public record Placement(String face, double hitX, double hitY, double hitZ, float yaw, float pitch) {
		public boolean hasHit() {
			return !Double.isNaN(hitX);
		}
	}

	public record ServerHello(int protocol, String server, String minecraft) {}

	/**
	 * {@code area} (null for viewers that may not move their area) says whether this is the viewer's own
	 * area rather than the server's default, and how big it may be made.
	 */
	public record RegionInfo(String dimension, Region region, String paletteVersion, int sectionCount, Area area, boolean keep) {
		public RegionInfo(String dimension, Region region, String paletteVersion, int sectionCount) {
			this(dimension, region, paletteVersion, sectionCount, null, false);
		}

		public RegionInfo(String dimension, Region region, String paletteVersion, int sectionCount, Area area) {
			this(dimension, region, paletteVersion, sectionCount, area, false);
		}
	}

	public record Area(boolean own, int maxWidth, int maxHeight) {}

	public record BlockChange(int x, int y, int z, String state) {}

	/**
	 * Where the viewer's device is, in world coordinates (already mapped from the table). Yaw and pitch are
	 * Minecraft angles in degrees: yaw 0 faces +Z (south), 90 faces -X; pitch +90 looks straight down.
	 * {@code headSize} is how big the device's user is at this scale, in blocks (0 = not sent).
	 */
	public record Pose(double x, double y, double z, float yaw, float pitch, double headSize) {}

	/**
	 * A player near the region, for the figures on the table. Position is the feet, in world coordinates.
	 * {@code yaw} is the body's facing, {@code headYaw} the head's, both Minecraft angles like {@link Pose}.
	 * {@code look} names their skinned model in {@code entity_models} (null: draw a plain figure).
	 */
	public record PlayerInfo(String id, String name, double x, double y, double z, float yaw, float headYaw,
			float pitch, boolean sneaking, String look) {
		public PlayerInfo(String id, String name, double x, double y, double z, float yaw, float headYaw, float pitch, boolean sneaking) {
			this(id, name, x, y, z, yaw, headYaw, pitch, sneaking, null);
		}

		public PlayerInfo withLook(String newLook) {
			return new PlayerInfo(id, name, x, y, z, yaw, headYaw, pitch, sneaking, newLook);
		}
	}

	/**
	 * Any other entity near the region: an animal or monster, a dropped item or a vehicle. {@code type} is its
	 * entity type ("minecraft:cow"); {@code width}/{@code height} its hitbox in blocks. {@code look} names a
	 * model from {@code entity_models} (null: draw a box), {@code scale} its size factor. A dropped item has
	 * {@code block} (a block state, drawn as a small block) or {@code item} (a flat texture), else neither.
	 */
	public record MobInfo(String id, String type, double x, double y, double z, float yaw, float headYaw, float pitch,
			float width, float height, String look, float scale, String block, String item) {}

	// ---- encoding ----

	public static String clientHello(String client) {
		return clientHello(client, "");
	}

	public static String clientHello(String client, String token) {
		return clientHello(client, token, null);
	}

	public static String clientHello(String client, String token, Region region) {
		JsonObject o = message(HELLO);
		o.addProperty("protocol", VERSION);
		o.addProperty("client", client);
		if (token != null && !token.isEmpty()) {
			o.addProperty("token", token);
		}
		if (region != null) {
			o.add("region", regionObject(region));
		}
		return GSON.toJson(o);
	}

	/** Asks to view another area: {@code null} goes back to the server's default area. */
	public static String regionRequest(Region region) {
		return regionRequest(region, false);
	}

	/** {@code keep}: send only what differs from the viewer's current area. */
	public static String regionRequest(Region region, boolean keep) {
		JsonObject o = message(REGION_REQUEST);
		if (keep) {
			o.addProperty("keep", true);
		}
		if (region == null) {
			o.addProperty("reset", true);
		} else {
			JsonObject r = regionObject(region);
			o.add("origin", r.get("origin"));
			o.add("size", r.get("size"));
		}
		return GSON.toJson(o);
	}

	private static JsonObject regionObject(Region r) {
		JsonObject o = new JsonObject();
		o.add("origin", vec(r.originX(), r.originY(), r.originZ()));
		o.add("size", vec(r.sizeX(), r.sizeY(), r.sizeZ()));
		return o;
	}

	public static String edit(Edit e) {
		JsonObject o = message(EDIT);
		o.addProperty("action", e.action());
		o.addProperty("x", e.x());
		o.addProperty("y", e.y());
		o.addProperty("z", e.z());
		if (e.state() != null) {
			o.addProperty("state", e.state());
		}
		Placement p = e.placement();
		if (p != null) {
			o.addProperty("face", p.face());
			if (p.hasHit()) {
				JsonObject hit = new JsonObject();
				hit.addProperty("x", p.hitX());
				hit.addProperty("y", p.hitY());
				hit.addProperty("z", p.hitZ());
				o.add("hit", hit);
			}
			o.addProperty("yaw", p.yaw());
			o.addProperty("pitch", p.pitch());
		}
		return GSON.toJson(o);
	}

	public static String serverHello(String server, String minecraft) {
		JsonObject o = message(HELLO);
		o.addProperty("protocol", VERSION);
		o.addProperty("server", server);
		o.addProperty("minecraft", minecraft);
		return GSON.toJson(o);
	}

	public static String regionInfo(RegionInfo info) {
		Region r = info.region();
		JsonObject o = message(REGION_INFO);
		o.addProperty("dimension", info.dimension());
		o.add("origin", vec(r.originX(), r.originY(), r.originZ()));
		o.add("size", vec(r.sizeX(), r.sizeY(), r.sizeZ()));
		o.addProperty("paletteVersion", info.paletteVersion());
		o.addProperty("sectionCount", info.sectionCount());
		if (info.area() != null) {
			JsonObject a = new JsonObject();
			a.addProperty("own", info.area().own());
			a.addProperty("maxWidth", info.area().maxWidth());
			a.addProperty("maxHeight", info.area().maxHeight());
			o.add("area", a);
		}
		if (info.keep()) {
			o.addProperty("keep", true);
		}
		return GSON.toJson(o);
	}

	public static String sectionSnapshot(SectionSnapshot s) {
		JsonObject o = message(SECTION_SNAPSHOT);
		o.add("section", vec(s.x(), s.y(), s.z()));
		JsonArray palette = new JsonArray();
		s.palette().forEach(palette::add);
		o.add("palette", palette);
		JsonArray indices = new JsonArray();
		for (int v : s.runs()) {
			indices.add(v);
		}
		o.add("indices", indices);
		return GSON.toJson(o);
	}

	public static String blockUpdate(List<BlockChange> blocks) {
		JsonObject o = message(BLOCK_UPDATE);
		JsonArray arr = new JsonArray();
		for (BlockChange b : blocks) {
			JsonObject e = vec(b.x(), b.y(), b.z());
			e.addProperty("state", b.state());
			arr.add(e);
		}
		o.add("blocks", arr);
		return GSON.toJson(o);
	}

	public static String pose(Pose p) {
		JsonObject o = message(POSE);
		JsonObject position = new JsonObject();
		position.addProperty("x", p.x());
		position.addProperty("y", p.y());
		position.addProperty("z", p.z());
		o.add("position", position);
		o.addProperty("yaw", p.yaw());
		o.addProperty("pitch", p.pitch());
		if (p.headSize() > 0) {
			o.addProperty("headSize", p.headSize());
		}
		return GSON.toJson(o);
	}

	/** One face of a block: texture name, clockwise quarter turns, tint 0xRRGGBB or -1. */
	public record FaceTexture(String texture, int rotation, int tint) {}

	/**
	 * Textures for block states, sent before the sections or updates that use them. {@code blocks} maps a
	 * state to its six faces (down, up, north, south, west, east); {@code textures} maps names to PNG bytes.
	 */
	public static String blockTextures(java.util.Map<String, List<FaceTexture>> blocks, java.util.Map<String, byte[]> textures) {
		return blockTextures(blocks, java.util.Map.of(), textures);
	}

	/** As above, plus blocks drawn from model boxes: {@code models} maps a state to its elements array (see the spec). */
	public static String blockTextures(java.util.Map<String, List<FaceTexture>> blocks, java.util.Map<String, JsonArray> models,
			java.util.Map<String, byte[]> textures) {
		JsonObject o = message(BLOCK_TEXTURES);
		JsonObject tex = new JsonObject();
		textures.forEach((name, png) -> tex.addProperty(name, java.util.Base64.getEncoder().encodeToString(png)));
		o.add("textures", tex);
		JsonObject b = new JsonObject();
		blocks.forEach((state, faces) -> {
			JsonArray arr = new JsonArray();
			for (FaceTexture f : faces) {
				JsonArray face = new JsonArray();
				face.add(f.texture());
				face.add(f.rotation());
				if (f.tint() >= 0) {
					face.add(String.format("#%06x", f.tint()));
				}
				arr.add(face);
			}
			b.add(state, arr);
		});
		models.forEach((state, elements) -> {
			JsonObject m = new JsonObject();
			m.add("elements", elements);
			b.add(state, m);
		});
		o.add("blocks", b);
		return GSON.toJson(o);
	}

	/**
	 * The players near the region. Positions are rounded to 1/100 block and angles to 1/10 degree, so a
	 * player standing still gives the same text every time and the server can skip resending it.
	 */
	public static String entities(List<PlayerInfo> players) {
		return entities(players, List.of());
	}

	/** Players and other entities (see {@link MobInfo}); {@code mobs} is left out when empty. */
	public static String entities(List<PlayerInfo> players, List<MobInfo> mobs) {
		JsonObject o = message(ENTITIES);
		if (!mobs.isEmpty()) {
			JsonArray arr = new JsonArray();
			for (MobInfo m : mobs) {
				JsonObject e = new JsonObject();
				e.addProperty("id", m.id());
				e.addProperty("type", m.type());
				JsonObject position = new JsonObject();
				position.addProperty("x", round(m.x(), 100));
				position.addProperty("y", round(m.y(), 100));
				position.addProperty("z", round(m.z(), 100));
				e.add("position", position);
				e.addProperty("yaw", round(m.yaw(), 10));
				e.addProperty("headYaw", round(m.headYaw(), 10));
				e.addProperty("pitch", round(m.pitch(), 10));
				JsonArray size = new JsonArray();
				size.add(round(m.width(), 100));
				size.add(round(m.height(), 100));
				e.add("size", size);
				if (m.look() != null) {
					e.addProperty("look", m.look());
				}
				if (m.scale() != 1f) {
					e.addProperty("scale", round(m.scale(), 1000));
				}
				if (m.block() != null) {
					e.addProperty("block", m.block());
				}
				if (m.item() != null) {
					e.addProperty("item", m.item());
				}
				arr.add(e);
			}
			o.add("mobs", arr);
		}
		appendPlayers(o, players);
		return GSON.toJson(o);
	}

	public static final String ENTITY_MODELS = "entity_models";

	/** Entity models by look key, and the PNGs they (and flat item icons) use, by texture name. */
	public static String entityModels(java.util.Map<String, JsonObject> models, java.util.Map<String, byte[]> textures) {
		JsonObject o = message(ENTITY_MODELS);
		JsonObject t = new JsonObject();
		textures.forEach((name, png) -> t.addProperty(name, java.util.Base64.getEncoder().encodeToString(png)));
		o.add("textures", t);
		JsonObject m = new JsonObject();
		models.forEach(m::add);
		o.add("models", m);
		return GSON.toJson(o);
	}

	public static List<MobInfo> parseMobs(JsonObject o) throws ProtocolException {
		expectType(o, ENTITIES);
		List<MobInfo> out = new ArrayList<>();
		if (!o.has("mobs")) {
			return out;
		}
		for (JsonElement el : o.getAsJsonArray("mobs")) {
			JsonObject m = el.getAsJsonObject();
			JsonObject v = m.getAsJsonObject("position");
			JsonArray size = m.getAsJsonArray("size");
			out.add(new MobInfo(string(m, "id"), string(m, "type"), number(v, "x"), number(v, "y"), number(v, "z"),
					(float) number(m, "yaw"), (float) number(m, "headYaw"), (float) number(m, "pitch"),
					size.get(0).getAsFloat(), size.get(1).getAsFloat(),
					m.has("look") ? m.get("look").getAsString() : null,
					m.has("scale") ? m.get("scale").getAsFloat() : 1f,
					m.has("block") ? m.get("block").getAsString() : null,
					m.has("item") ? m.get("item").getAsString() : null));
		}
		return out;
	}

	private static void appendPlayers(JsonObject o, List<PlayerInfo> players) {
		JsonArray arr = new JsonArray();
		for (PlayerInfo p : players) {
			JsonObject e = new JsonObject();
			e.addProperty("id", p.id());
			e.addProperty("name", p.name());
			JsonObject position = new JsonObject();
			position.addProperty("x", round(p.x(), 100));
			position.addProperty("y", round(p.y(), 100));
			position.addProperty("z", round(p.z(), 100));
			e.add("position", position);
			e.addProperty("yaw", round(p.yaw(), 10));
			e.addProperty("headYaw", round(p.headYaw(), 10));
			e.addProperty("pitch", round(p.pitch(), 10));
			if (p.sneaking()) {
				e.addProperty("sneaking", true);
			}
			if (p.look() != null) {
				e.addProperty("look", p.look());
			}
			arr.add(e);
		}
		o.add("players", arr);
	}

	/** The blocks a viewer can place, by tab. Each block is {@code [state, name]}. */
	public static String blockCatalog(List<CatalogTab> tabs) {
		JsonObject o = message(BLOCK_CATALOG);
		JsonArray arr = new JsonArray();
		for (CatalogTab tab : tabs) {
			JsonObject t = new JsonObject();
			t.addProperty("name", tab.name());
			JsonArray blocks = new JsonArray();
			for (CatalogEntry e : tab.blocks()) {
				JsonArray b = new JsonArray();
				b.add(e.state());
				b.add(e.name());
				blocks.add(b);
			}
			t.add("blocks", blocks);
			arr.add(t);
		}
		o.add("tabs", arr);
		return GSON.toJson(o);
	}

	public static String texturesRequest(List<String> states) {
		JsonObject o = message(TEXTURES_REQUEST);
		JsonArray arr = new JsonArray();
		states.forEach(arr::add);
		o.add("states", arr);
		return GSON.toJson(o);
	}

	private static double round(double value, double steps) {
		double r = Math.round(value * steps) / steps;
		return r == 0 ? 0 : r; // no "-0.0"
	}

	public static String error(String messageText) {
		JsonObject o = message(ERROR);
		o.addProperty("message", messageText);
		return GSON.toJson(o);
	}

	// ---- decoding ----

	/** Parses a text frame into a JSON object that has a string {@code type}. */
	public static JsonObject parse(String text) throws ProtocolException {
		JsonElement element;
		try {
			element = JsonParser.parseString(text);
		} catch (JsonParseException e) {
			throw new ProtocolException("not valid JSON", e);
		}
		if (!element.isJsonObject()) {
			throw new ProtocolException("message must be a JSON object");
		}
		JsonObject o = element.getAsJsonObject();
		type(o);
		return o;
	}

	public static String type(JsonObject o) throws ProtocolException {
		return string(o, "type");
	}

	public static ClientHello parseClientHello(JsonObject o) throws ProtocolException {
		expectType(o, HELLO);
		Region region = null;
		if (o.has("region")) {
			JsonElement r = o.get("region");
			if (!r.isJsonObject()) {
				throw new ProtocolException("'region' must be an object");
			}
			region = parseRegion(r.getAsJsonObject());
		}
		return new ClientHello(integer(o, "protocol"), o.has("client") ? string(o, "client") : "unknown",
				o.has("token") ? string(o, "token") : "", region);
	}

	/**
	 * The area a viewer asks for, or null for "back to the server's default". The server still checks
	 * it against its limits.
	 */
	public static Region parseRegionRequest(JsonObject o) throws ProtocolException {
		expectType(o, REGION_REQUEST);
		if (flag(o, "reset")) {
			return null;
		}
		return parseRegion(o);
	}

	/**
	 * True if a region_request asks to keep what the viewer already has: the server then sends only the
	 * sections that differ (the viewer pans inside a buffer and fetches more at its edge).
	 */
	public static boolean regionRequestKeeps(JsonObject o) {
		return flag(o, "keep");
	}

	private static boolean flag(JsonObject o, String key) {
		JsonElement e = o.get(key);
		return e != null && e.isJsonPrimitive() && e.getAsJsonPrimitive().isBoolean() && e.getAsBoolean();
	}

	/** {@code origin} and {@code size} objects into a region; sizes must be positive. */
	private static Region parseRegion(JsonObject o) throws ProtocolException {
		int[] origin = vec(o, "origin");
		int[] size = vec(o, "size");
		try {
			return new Region(origin[0], origin[1], origin[2], size[0], size[1], size[2]);
		} catch (IllegalArgumentException e) {
			throw new ProtocolException(e.getMessage(), e);
		}
	}

	public static ServerHello parseServerHello(JsonObject o) throws ProtocolException {
		expectType(o, HELLO);
		return new ServerHello(integer(o, "protocol"), string(o, "server"), string(o, "minecraft"));
	}

	public static RegionInfo parseRegionInfo(JsonObject o) throws ProtocolException {
		expectType(o, REGION_INFO);
		Area area = null;
		if (o.has("area") && o.get("area").isJsonObject()) {
			JsonObject a = o.getAsJsonObject("area");
			area = new Area(a.has("own") && a.get("own").getAsBoolean(), integer(a, "maxWidth"), integer(a, "maxHeight"));
		}
		return new RegionInfo(string(o, "dimension"), parseRegion(o), string(o, "paletteVersion"),
				integer(o, "sectionCount"), area, flag(o, "keep"));
	}

	public static SectionSnapshot parseSectionSnapshot(JsonObject o) throws ProtocolException {
		expectType(o, SECTION_SNAPSHOT);
		int[] section = vec(o, "section");
		List<String> palette = new ArrayList<>();
		for (JsonElement e : array(o, "palette")) {
			palette.add(asString(e, "palette entry"));
		}
		JsonArray indices = array(o, "indices");
		int[] runs = new int[indices.size()];
		for (int i = 0; i < runs.length; i++) {
			runs[i] = asInt(indices.get(i), "indices entry");
		}
		SectionSnapshot snapshot = new SectionSnapshot(section[0], section[1], section[2], List.copyOf(palette), runs);
		snapshot.decodeIndices(); // validate
		return snapshot;
	}

	public static List<BlockChange> parseBlockUpdate(JsonObject o) throws ProtocolException {
		expectType(o, BLOCK_UPDATE);
		List<BlockChange> out = new ArrayList<>();
		for (JsonElement e : array(o, "blocks")) {
			if (!e.isJsonObject()) {
				throw new ProtocolException("blocks entries must be objects");
			}
			JsonObject b = e.getAsJsonObject();
			out.add(new BlockChange(integer(b, "x"), integer(b, "y"), integer(b, "z"), string(b, "state")));
		}
		return out;
	}

	/** Parses a pose. Yaw is wrapped to -180..180 and pitch clamped to -90..90; all numbers must be finite. */
	public static Pose parsePose(JsonObject o) throws ProtocolException {
		expectType(o, POSE);
		JsonElement e = o.get("position");
		if (e == null || !e.isJsonObject()) {
			throw new ProtocolException("missing object 'position'");
		}
		JsonObject p = e.getAsJsonObject();
		double yaw = number(o, "yaw");
		double pitch = number(o, "pitch");
		double headSize = o.has("headSize") ? number(o, "headSize") : 0;
		if (headSize < 0) {
			throw new ProtocolException("'headSize' must not be negative");
		}
		yaw = ((yaw % 360) + 540) % 360 - 180;
		pitch = Math.max(-90, Math.min(90, pitch));
		return new Pose(number(p, "x"), number(p, "y"), number(p, "z"), (float) yaw, (float) pitch, headSize);
	}

	public static Edit parseEdit(JsonObject o) throws ProtocolException {
		expectType(o, EDIT);
		String action = string(o, "action");
		int x = integer(o, "x"), y = integer(o, "y"), z = integer(o, "z");
		return switch (action) {
			case BREAK -> new Edit(BREAK, x, y, z, null);
			case PLACE -> new Edit(PLACE, x, y, z, string(o, "state"), parsePlacement(o));
			default -> throw new ProtocolException("'action' must be 'break' or 'place'");
		};
	}

	/** The optional aim of a place: null without {@code face}. Yaw is wrapped and pitch clamped like a pose. */
	private static Placement parsePlacement(JsonObject o) throws ProtocolException {
		if (!o.has("face")) {
			return null;
		}
		String face = string(o, "face");
		if (!FACES.contains(face)) {
			throw new ProtocolException("'face' must be one of " + FACES);
		}
		double hx = Double.NaN, hy = Double.NaN, hz = Double.NaN;
		JsonElement hit = o.get("hit");
		if (hit != null) {
			if (!hit.isJsonObject()) {
				throw new ProtocolException("'hit' must be an object");
			}
			JsonObject h = hit.getAsJsonObject();
			hx = number(h, "x");
			hy = number(h, "y");
			hz = number(h, "z");
		}
		double yaw = o.has("yaw") ? number(o, "yaw") : 0;
		double pitch = o.has("pitch") ? number(o, "pitch") : 0;
		yaw = ((yaw % 360) + 540) % 360 - 180;
		pitch = Math.max(-90, Math.min(90, pitch));
		return new Placement(face, hx, hy, hz, (float) yaw, (float) pitch);
	}

	public static List<PlayerInfo> parseEntities(JsonObject o) throws ProtocolException {
		expectType(o, ENTITIES);
		List<PlayerInfo> out = new ArrayList<>();
		for (JsonElement e : array(o, "players")) {
			if (!e.isJsonObject()) {
				throw new ProtocolException("players entries must be objects");
			}
			JsonObject p = e.getAsJsonObject();
			JsonElement pos = p.get("position");
			if (pos == null || !pos.isJsonObject()) {
				throw new ProtocolException("missing object 'position'");
			}
			JsonObject v = pos.getAsJsonObject();
			boolean sneaking = p.has("sneaking") && p.get("sneaking").isJsonPrimitive() && p.get("sneaking").getAsBoolean();
			double yaw = number(p, "yaw");
			out.add(new PlayerInfo(string(p, "id"), string(p, "name"), number(v, "x"), number(v, "y"), number(v, "z"),
					(float) yaw, (float) (p.has("headYaw") ? number(p, "headYaw") : yaw), (float) number(p, "pitch"), sneaking,
					p.has("look") && p.get("look").isJsonPrimitive() ? p.get("look").getAsString() : null));
		}
		return out;
	}

	public static List<CatalogTab> parseBlockCatalog(JsonObject o) throws ProtocolException {
		expectType(o, BLOCK_CATALOG);
		List<CatalogTab> tabs = new ArrayList<>();
		for (JsonElement e : array(o, "tabs")) {
			if (!e.isJsonObject()) {
				throw new ProtocolException("tabs entries must be objects");
			}
			JsonObject t = e.getAsJsonObject();
			List<CatalogEntry> blocks = new ArrayList<>();
			for (JsonElement b : array(t, "blocks")) {
				if (!b.isJsonArray() || b.getAsJsonArray().size() < 2) {
					throw new ProtocolException("blocks entries must be [state, name]");
				}
				JsonArray pair = b.getAsJsonArray();
				blocks.add(new CatalogEntry(asString(pair.get(0), "block state"), asString(pair.get(1), "block name")));
			}
			tabs.add(new CatalogTab(string(t, "name"), blocks));
		}
		return tabs;
	}

	/** The block states a viewer wants textures for (at most {@link #MAX_TEXTURE_REQUEST}). */
	public static List<String> parseTexturesRequest(JsonObject o) throws ProtocolException {
		expectType(o, TEXTURES_REQUEST);
		JsonArray arr = array(o, "states");
		if (arr.size() > MAX_TEXTURE_REQUEST) {
			throw new ProtocolException("at most " + MAX_TEXTURE_REQUEST + " states per request");
		}
		List<String> out = new ArrayList<>(arr.size());
		for (JsonElement e : arr) {
			out.add(asString(e, "state"));
		}
		return out;
	}

	public static String parseError(JsonObject o) throws ProtocolException {
		expectType(o, ERROR);
		return string(o, "message");
	}

	// ---- helpers ----

	private static JsonObject message(String type) {
		JsonObject o = new JsonObject();
		o.addProperty("type", type);
		return o;
	}

	private static JsonObject vec(int x, int y, int z) {
		JsonObject o = new JsonObject();
		o.addProperty("x", x);
		o.addProperty("y", y);
		o.addProperty("z", z);
		return o;
	}

	private static void expectType(JsonObject o, String expected) throws ProtocolException {
		String actual = type(o);
		if (!expected.equals(actual)) {
			throw new ProtocolException("expected type '" + expected + "', got '" + actual + "'");
		}
	}

	private static int[] vec(JsonObject o, String key) throws ProtocolException {
		JsonElement e = o.get(key);
		if (e == null || !e.isJsonObject()) {
			throw new ProtocolException("missing object '" + key + "'");
		}
		JsonObject v = e.getAsJsonObject();
		return new int[] {integer(v, "x"), integer(v, "y"), integer(v, "z")};
	}

	private static JsonArray array(JsonObject o, String key) throws ProtocolException {
		JsonElement e = o.get(key);
		if (e == null || !e.isJsonArray()) {
			throw new ProtocolException("missing array '" + key + "'");
		}
		return e.getAsJsonArray();
	}

	private static String string(JsonObject o, String key) throws ProtocolException {
		return asString(o.get(key), "'" + key + "'");
	}

	private static int integer(JsonObject o, String key) throws ProtocolException {
		return asInt(o.get(key), "'" + key + "'");
	}

	private static double number(JsonObject o, String key) throws ProtocolException {
		JsonElement e = o.get(key);
		if (e == null || !e.isJsonPrimitive() || !e.getAsJsonPrimitive().isNumber()) {
			throw new ProtocolException("'" + key + "' must be a number");
		}
		double d = e.getAsDouble();
		if (!Double.isFinite(d)) {
			throw new ProtocolException("'" + key + "' must be finite");
		}
		return d;
	}

	private static String asString(JsonElement e, String what) throws ProtocolException {
		if (e == null || !e.isJsonPrimitive() || !e.getAsJsonPrimitive().isString()) {
			throw new ProtocolException(what + " must be a string");
		}
		return e.getAsString();
	}

	private static int asInt(JsonElement e, String what) throws ProtocolException {
		if (e == null || !e.isJsonPrimitive() || !e.getAsJsonPrimitive().isNumber()) {
			throw new ProtocolException(what + " must be a number");
		}
		double d = e.getAsDouble();
		if (d != Math.rint(d) || d < Integer.MIN_VALUE || d > Integer.MAX_VALUE) {
			throw new ProtocolException(what + " must be an integer");
		}
		return (int) d;
	}
}
