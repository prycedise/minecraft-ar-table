package com.mcartable.textures;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.zip.ZipEntry;
import java.util.zip.ZipFile;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

/**
 * Works out which texture each face of a block state shows, by reading blockstate and model JSON the
 * way the game does (variants, model parents, {@code #texture} variables, x/y rotation, uvlock), and
 * hands out the PNGs. Textures come from the user's own game files or resource packs at runtime; none
 * are shipped with the mod.
 * <p>
 * Only the first full-cube element of a model is used, which is what the viewer draws. Blocks without
 * one (water, lava, stairs...) show their particle texture on every face.
 */
public final class TextureLibrary {
	private static final Logger LOGGER = LoggerFactory.getLogger("artable");

	/** Face order used on the wire: down, up, north, south, west, east (Minecraft's Direction order). */
	public static final String[] FACES = {"down", "up", "north", "south", "west", "east"};
	private static final int[][] NORMALS = {{0, -1, 0}, {0, 1, 0}, {0, 0, -1}, {0, 0, 1}, {-1, 0, 0}, {1, 0, 0}};
	/** Which way the top of the texture points on each face, unrotated (see {@link #rotationSteps}). */
	private static final int[][] UPS = {{0, 0, 1}, {0, 0, -1}, {0, 1, 0}, {0, 1, 0}, {0, 1, 0}, {0, 1, 0}};

	/** What one face shows. {@code rotation} is clockwise quarter turns; {@code tint} is 0xRRGGBB or -1 for none. */
	public record Face(String texture, int rotation, int tint) {}

	/** Reads a file such as {@code assets/minecraft/blockstates/stone.json}; null if missing. */
	public interface Resources {
		byte[] read(String path) throws IOException;
	}

	private final Resources resources;
	private final Map<String, Model> modelCache = new ConcurrentHashMap<>();
	private final Map<String, JsonObject> jsonCache = new ConcurrentHashMap<>();
	private final Map<String, byte[]> pngCache = new ConcurrentHashMap<>();

	public TextureLibrary(Resources resources) {
		this.resources = resources;
	}

	/** A block's look: a plain cube ({@code cube}, six faces) or boxes from its model ({@code elements}). */
	public record Model(Face[] cube, List<Element> elements) {}

	/** One face of a model box. {@code uv} is [u1, v1, u2, v2] in texels (0-16); {@code cullface} may be null. */
	public record ElementFace(String texture, double[] uv, int rotation, int tint, String cullface) {}

	/**
	 * One box of a model, in texels (0-16). {@code axis}/{@code angle}/{@code origin}/{@code rescale} are the
	 * element's own rotation (angle 0 for none); {@code x}/{@code y} the blockstate's rotation of the whole model.
	 * Faces are keyed down, up, north, south, west, east.
	 */
	public record Element(double[] from, double[] to, String axis, double angle, double[] origin, boolean rescale,
			int x, int y, Map<String, ElementFace> faces) {}

	private static final Model NONE = new Model(null, null);

	/** The six faces of a plain-cube state like {@code minecraft:oak_log[axis=x]}, or null if it is not a cube. */
	public Face[] faces(String state) {
		Model m = model(state);
		return m == null ? null : m.cube();
	}

	/** The look of a state, or null if there is no model or texture for it. */
	public Model model(String state) {
		Model cached = modelCache.get(state);
		if (cached != null) {
			return cached == NONE ? null : cached;
		}
		Model model;
		try {
			model = resolve(state);
		} catch (RuntimeException | IOException e) {
			LOGGER.debug("No model for {}: {}", state, e.toString());
			model = null;
		}
		modelCache.put(state, model == null ? NONE : model);
		return model;
	}
	/** The PNG for a texture like {@code minecraft:block/stone}, or null if missing. */
	public byte[] png(String texture) {
		byte[] cached = pngCache.get(texture);
		if (cached != null) {
			return cached.length == 0 ? null : cached;
		}
		byte[] data = null;
		try {
			data = resources.read(assetPath(texture, "textures", ".png"));
		} catch (IOException e) {
			LOGGER.debug("Cannot read texture {}: {}", texture, e.toString());
		}
		pngCache.put(texture, data == null ? new byte[0] : data);
		return data;
	}

	private final Map<String, String> itemTextureCache = new ConcurrentHashMap<>();

	/**
	 * The flat texture an item like {@code minecraft:diamond} is drawn with (its model's {@code layer0}, found
	 * through {@code items/<id>.json}), or null if there is none (block items, special models).
	 */
	public String itemTexture(String itemId) {
		String cached = itemTextureCache.get(itemId);
		if (cached != null) {
			return cached.isEmpty() ? null : cached;
		}
		String texture = null;
		try {
			JsonObject item = json(assetPath(itemId, "items", ".json"));
			String model = item == null ? null : firstModel(item.get("model"), 0);
			if (model != null) {
				String layer = load(model).textures().get("layer0");
				if (layer != null && !layer.startsWith("#")) {
					texture = layer.contains(":") ? layer : "minecraft:" + layer;
				}
			}
		} catch (RuntimeException | IOException e) {
			LOGGER.debug("No item texture for {}: {}", itemId, e.toString());
		}
		if (texture != null && png(texture) == null) {
			texture = null;
		}
		itemTextureCache.put(itemId, texture == null ? "" : texture);
		return texture;
	}

	/** The first plain model id in an item definition (which may nest conditions, selects and so on). */
	private static String firstModel(JsonElement e, int depth) {
		if (e == null || depth > 8) {
			return null;
		}
		if (e.isJsonObject()) {
			JsonObject o = e.getAsJsonObject();
			if (o.has("model") && o.get("model").isJsonPrimitive()) {
				return o.get("model").getAsString();
			}
			for (Map.Entry<String, JsonElement> child : o.entrySet()) {
				String found = firstModel(child.getValue(), depth + 1);
				if (found != null) {
					return found;
				}
			}
		} else if (e.isJsonArray()) {
			for (JsonElement child : e.getAsJsonArray()) {
				String found = firstModel(child, depth + 1);
				if (found != null) {
					return found;
				}
			}
		}
		return null;
	}

	/** Elements as sent to viewers (see block_textures in docs/protocol.md). */
	public static JsonArray toJson(List<Element> elements) {
		JsonArray out = new JsonArray();
		for (Element e : elements) {
			JsonObject o = new JsonObject();
			o.add("from", numbers(e.from()));
			o.add("to", numbers(e.to()));
			if (e.angle() != 0) {
				JsonObject r = new JsonObject();
				r.addProperty("axis", e.axis());
				r.addProperty("angle", e.angle());
				r.add("origin", numbers(e.origin()));
				if (e.rescale()) r.addProperty("rescale", true);
				o.add("rotation", r);
			}
			if (Math.floorMod(e.x(), 360) != 0) o.addProperty("x", Math.floorMod(e.x(), 360));
			if (Math.floorMod(e.y(), 360) != 0) o.addProperty("y", Math.floorMod(e.y(), 360));
			JsonObject faces = new JsonObject();
			e.faces().forEach((dir, f) -> {
				JsonObject fo = new JsonObject();
				fo.addProperty("texture", f.texture());
				fo.add("uv", numbers(f.uv()));
				if (f.rotation() != 0) fo.addProperty("rotation", f.rotation());
				if (f.tint() >= 0) fo.addProperty("tint", String.format("#%06x", f.tint()));
				if (f.cullface() != null) fo.addProperty("cull", f.cullface());
				faces.add(dir, fo);
			});
			o.add("faces", faces);
			out.add(o);
		}
		return out;
	}

	private static JsonArray numbers(double[] values) {
		JsonArray a = new JsonArray();
		for (double v : values) {
			if (v == Math.rint(v)) a.add((long) v); else a.add(v);
		}
		return a;
	}
	/** A model file with its parents applied: merged textures and the nearest elements. */
	private record Loaded(Map<String, String> textures, JsonArray elements) {}

	private Loaded load(String model) throws IOException {
		Map<String, String> textures = new HashMap<>();
		JsonArray elements = null;
		for (int depth = 0; model != null && depth < 16; depth++) {
			JsonObject m = json(assetPath(model, "models", ".json"));
			if (m == null) {
				break;
			}
			if (m.has("textures")) {
				for (Map.Entry<String, JsonElement> e : m.getAsJsonObject("textures").entrySet()) {
					JsonElement v = e.getValue();
					if (v.isJsonPrimitive()) {
						textures.putIfAbsent(e.getKey(), v.getAsString());
					} else if (v.isJsonObject() && v.getAsJsonObject().has("sprite")) {
						// newer form: {"sprite": "minecraft:block/glass", "force_translucent": true}
						textures.putIfAbsent(e.getKey(), v.getAsJsonObject().get("sprite").getAsString());
					}
				}
			}
			if (elements == null && m.has("elements")) {
				elements = m.getAsJsonArray("elements");
			}
			model = m.has("parent") ? m.get("parent").getAsString() : null;
		}
		return new Loaded(textures, elements);
	}

	private Model resolve(String state) throws IOException {
		int bracket = state.indexOf('[');
		String block = bracket < 0 ? state : state.substring(0, bracket);
		Map<String, String> props = new HashMap<>();
		if (bracket >= 0 && state.endsWith("]")) {
			for (String kv : state.substring(bracket + 1, state.length() - 1).split(",")) {
				int eq = kv.indexOf('=');
				if (eq > 0) {
					props.put(kv.substring(0, eq).trim(), kv.substring(eq + 1).trim());
				}
			}
		}
		JsonObject blockstate = json(assetPath(block, "blockstates", ".json"));
		if (blockstate == null) {
			return null;
		}
		List<JsonObject> parts = pickParts(blockstate, props);
		if (parts.isEmpty()) {
			return null;
		}
		int tintColor = tintFor(block, props);

		if (parts.size() == 1) {
			JsonObject variant = parts.get(0);
			Loaded loaded = load(variant.get("model").getAsString());
			Face[] cube = cube(loaded, variant, tintColor);
			if (cube != null) {
				return new Model(cube, null);
			}
			if (loaded.elements() == null || loaded.elements().isEmpty()) {
				// no shape of its own (water, lava): the particle texture on a cube
				String particle = lookup(loaded.textures(), "#particle");
				if (particle == null) {
					return null;
				}
				int tint = block.endsWith(":water") ? tintColor : -1;
				Face[] faces = new Face[6];
				for (int i = 0; i < 6; i++) {
					faces[i] = new Face(particle, 0, tint);
				}
				return new Model(faces, null);
			}
		}

		List<Element> elements = new ArrayList<>();
		for (JsonObject part : parts) {
			Loaded loaded = load(part.get("model").getAsString());
			if (loaded.elements() == null) {
				continue;
			}
			int rx = part.has("x") ? part.get("x").getAsInt() : 0;
			int ry = part.has("y") ? part.get("y").getAsInt() : 0;
			for (JsonElement el : loaded.elements()) {
				Element e = element(el.getAsJsonObject(), loaded.textures(), rx, ry, tintColor);
				if (e != null) {
					elements.add(e);
				}
			}
		}
		if (block.equals("minecraft:bell")) {
			elements.addAll(bellBody());
		}
		return elements.isEmpty() ? null : new Model(null, elements);
	}

	/** The six faces if the model is a plain full cube (first full-size element with all six faces), else null. */
	private static Face[] cube(Loaded loaded, JsonObject variant, int tintColor) {
		if (loaded.elements() == null) {
			return null;
		}
		JsonObject cubeFaces = null;
		for (JsonElement el : loaded.elements()) {
			JsonObject o = el.getAsJsonObject();
			if (isFullCube(o) && o.has("faces")) {
				cubeFaces = o.getAsJsonObject("faces");
				break;
			}
		}
		if (cubeFaces == null) {
			return null;
		}
		int rx = variant.has("x") ? variant.get("x").getAsInt() : 0;
		int ry = variant.has("y") ? variant.get("y").getAsInt() : 0;
		boolean uvlock = variant.has("uvlock") && variant.get("uvlock").getAsBoolean();
		Face[] out = new Face[6];
		for (int world = 0; world < 6; world++) {
			int modelFace = -1;
			for (int f = 0; f < 6; f++) {
				if (java.util.Arrays.equals(rotate(NORMALS[f], rx, ry), NORMALS[world])) {
					modelFace = f;
					break;
				}
			}
			JsonObject face = modelFace >= 0 && cubeFaces.has(FACES[modelFace]) ? cubeFaces.getAsJsonObject(FACES[modelFace]) : null;
			if (face == null || !face.has("texture") || !fullUv(face)) {
				return null; // an open side or a partial texture: draw the real model
			}
			String texture = lookup(loaded.textures(), face.get("texture").getAsString());
			if (texture == null) {
				return null;
			}
			int steps = face.has("rotation") ? face.get("rotation").getAsInt() / 90 : 0;
			if (!uvlock) {
				steps += rotationSteps(rotate(UPS[modelFace], rx, ry), world);
			}
			out[world] = new Face(texture, Math.floorMod(steps, 4), face.has("tintindex") ? tintColor : -1);
		}
		return out;
	}

	private static boolean fullUv(JsonObject face) {
		if (!face.has("uv")) {
			return true;
		}
		JsonArray uv = face.getAsJsonArray("uv");
		return uv.size() == 4 && Math.abs(uv.get(0).getAsDouble() - uv.get(2).getAsDouble()) == 16
				&& Math.abs(uv.get(1).getAsDouble() - uv.get(3).getAsDouble()) == 16;
	}

	private static Element element(JsonObject o, Map<String, String> textures, int rx, int ry, int tintColor) {
		double[] from = vec(o.getAsJsonArray("from"));
		double[] to = vec(o.getAsJsonArray("to"));
		if (from == null || to == null || !o.has("faces")) {
			return null;
		}
		String axis = "y";
		double angle = 0;
		double[] origin = {8, 8, 8};
		boolean rescale = false;
		if (o.has("rotation")) {
			JsonObject r = o.getAsJsonObject("rotation");
			if (r.has("origin")) {
				double[] or = vec(r.getAsJsonArray("origin"));
				if (or != null) origin = or;
			}
			rescale = r.has("rescale") && r.get("rescale").getAsBoolean();
			if (r.has("axis") && r.has("angle")) {
				axis = r.get("axis").getAsString();
				angle = r.get("angle").getAsDouble();
			} else {
				for (String a : new String[] {"x", "y", "z"}) {
					if (r.has(a) && r.get(a).getAsDouble() != 0) {
						axis = a;
						angle = r.get(a).getAsDouble();
						break;
					}
				}
			}
		}
		Map<String, ElementFace> faces = new java.util.LinkedHashMap<>();
		for (Map.Entry<String, JsonElement> e : o.getAsJsonObject("faces").entrySet()) {
			String dir = e.getKey().equals("bottom") ? "down" : e.getKey();
			JsonObject face = e.getValue().getAsJsonObject();
			String texture = face.has("texture") ? lookup(textures, face.get("texture").getAsString()) : null;
			if (texture == null) {
				continue;
			}
			double[] uv = face.has("uv") ? uv(face.getAsJsonArray("uv")) : null;
			if (uv == null) {
				uv = defaultUv(dir, from, to);
			}
			int rotation = face.has("rotation") ? Math.floorMod(face.get("rotation").getAsInt() / 90, 4) : 0;
			String cull = face.has("cullface") ? face.get("cullface").getAsString() : null;
			if ("bottom".equals(cull)) cull = "down";
			faces.put(dir, new ElementFace(texture, uv, rotation, face.has("tintindex") ? tintColor : -1, cull));
		}
		return faces.isEmpty() ? null : new Element(from, to, axis, angle, origin, rescale, rx, ry, faces);
	}

	/** What the game uses when a face gives no uv: the box's extent on that face. */
	static double[] defaultUv(String face, double[] f, double[] t) {
		return switch (face) {
			case "down" -> new double[] {f[0], 16 - t[2], t[0], 16 - f[2]};
			case "up" -> new double[] {f[0], f[2], t[0], t[2]};
			case "north" -> new double[] {16 - t[0], 16 - t[1], 16 - f[0], 16 - f[1]};
			case "south" -> new double[] {f[0], 16 - t[1], t[0], 16 - f[1]};
			case "west" -> new double[] {f[2], 16 - t[1], t[2], 16 - f[1]};
			default -> new double[] {16 - t[2], 16 - t[1], 16 - f[2], 16 - f[1]}; // east
		};
	}

	private static double[] vec(JsonArray a) {
		if (a == null || a.size() != 3) return null;
		return new double[] {a.get(0).getAsDouble(), a.get(1).getAsDouble(), a.get(2).getAsDouble()};
	}

	private static double[] uv(JsonArray a) {
		if (a == null || a.size() != 4) return null;
		return new double[] {a.get(0).getAsDouble(), a.get(1).getAsDouble(), a.get(2).getAsDouble(), a.get(3).getAsDouble()};
	}
	/** Quarter turns (clockwise, seen from outside) that take a face's normal "up" to {@code up}. */
	static int rotationSteps(int[] up, int world) {
		int[] u = UPS[world];
		int[] n = NORMALS[world];
		int[] right = {u[1] * n[2] - u[2] * n[1], u[2] * n[0] - u[0] * n[2], u[0] * n[1] - u[1] * n[0]};
		if (java.util.Arrays.equals(up, u)) return 0;
		if (java.util.Arrays.equals(up, right)) return 1;
		if (java.util.Arrays.equals(up, new int[] {-u[0], -u[1], -u[2]})) return 2;
		return 3;
	}

	/** The game's variant rotation: x degrees about X, then y degrees about Y, both turning "backwards". */
	static int[] rotate(int[] v, int xDegrees, int yDegrees) {
		int x = v[0], y = v[1], z = v[2];
		for (int i = 0; i < Math.floorMod(xDegrees / 90, 4); i++) {
			int ny = z, nz = -y; // up -> north
			y = ny;
			z = nz;
		}
		for (int i = 0; i < Math.floorMod(yDegrees / 90, 4); i++) {
			int nx = -z, nz = x; // north -> east
			x = nx;
			z = nz;
		}
		return new int[] {x, y, z};
	}

	private static boolean isFullCube(JsonObject element) {
		if (element.has("rotation")) {
			JsonObject r = element.getAsJsonObject("rotation");
			if (r.has("angle") && r.get("angle").getAsDouble() != 0) {
				return false;
			}
		}
		return isVec(element.getAsJsonArray("from"), 0) && isVec(element.getAsJsonArray("to"), 16);
	}

	private static boolean isVec(JsonArray a, double value) {
		if (a == null || a.size() != 3) return false;
		for (JsonElement e : a) {
			if (e.getAsDouble() != value) return false;
		}
		return true;
	}

	/** Follows {@code #name} references until a real texture path. */
	private static String lookup(Map<String, String> textures, String ref) {
		for (int i = 0; ref != null && ref.startsWith("#") && i < 16; i++) {
			ref = textures.get(ref.substring(1));
		}
		if (ref == null || ref.startsWith("#")) {
			return null;
		}
		return ref.contains(":") ? ref : "minecraft:" + ref;
	}

	/** The blockstate entries that apply: one variant, or every multipart part whose condition holds. */
	private static List<JsonObject> pickParts(JsonObject blockstate, Map<String, String> props) {
		List<JsonObject> out = new ArrayList<>();
		if (blockstate.has("variants")) {
			for (Map.Entry<String, JsonElement> e : blockstate.getAsJsonObject("variants").entrySet()) {
				if (matches(e.getKey(), props)) {
					out.add(first(e.getValue()));
					break;
				}
			}
		} else if (blockstate.has("multipart")) {
			for (JsonElement p : blockstate.getAsJsonArray("multipart")) {
				JsonObject part = p.getAsJsonObject();
				if (!part.has("when") || when(part.getAsJsonObject("when"), props)) {
					out.add(first(part.get("apply")));
				}
			}
		}
		return out;
	}

	private static JsonObject first(JsonElement e) {
		return e.isJsonArray() ? e.getAsJsonArray().get(0).getAsJsonObject() : e.getAsJsonObject();
	}

	/** A multipart condition: {"north": "true"}, {"east": "low|tall"}, {"OR": [...]}, {"AND": [...]}. */
	static boolean when(JsonObject cond, Map<String, String> props) {
		for (Map.Entry<String, JsonElement> e : cond.entrySet()) {
			String key = e.getKey();
			if (key.equals("OR") || key.equals("AND")) {
				boolean any = false, all = true;
				for (JsonElement c : e.getValue().getAsJsonArray()) {
					boolean ok = when(c.getAsJsonObject(), props);
					any |= ok;
					all &= ok;
				}
				if (key.equals("OR") ? !any : !all) return false;
				continue;
			}
			String value = props.get(key);
			String wanted = e.getValue().getAsString();
			boolean negate = wanted.startsWith("!");
			boolean hit = value != null && java.util.Arrays.asList((negate ? wanted.substring(1) : wanted).split("\\|")).contains(value);
			if (hit == negate) return false;
		}
		return true;
	}
	private static boolean matches(String key, Map<String, String> props) {
		if (key.isEmpty() || key.equals("normal")) {
			return true;
		}
		for (String cond : key.split(",")) {
			int eq = cond.indexOf('=');
			if (eq < 0 || !cond.substring(eq + 1).equals(props.get(cond.substring(0, eq)))) {
				return false;
			}
		}
		return true;
	}

	static int tintFor(String block) {
		return tintFor(block, Map.of());
	}

	/**
	 * The colour a tinted face is multiplied by. Biome colours are worked out by the client; these are the
	 * plains defaults. Redstone and stems depend on the block state, as in the game.
	 */
	static int tintFor(String block, Map<String, String> props) {
		String name = block.substring(block.indexOf(':') + 1);
		switch (name) {
			case "redstone_wire": {
				float f = intProp(props, "power", 0) / 15f;
				float r = f * 0.6f + (f > 0 ? 0.4f : 0.3f);
				float g = Math.max(0f, Math.min(1f, f * f * 0.7f - 0.5f));
				float b = Math.max(0f, Math.min(1f, f * f * 0.6f - 0.7f));
				return (Math.round(r * 255) << 16) | (Math.round(g * 255) << 8) | Math.round(b * 255);
			}
			case "pumpkin_stem":
			case "melon_stem": {
				int age = intProp(props, "age", 0);
				return (age * 32 << 16) | ((255 - age * 8) << 8) | (age * 4);
			}
			case "attached_pumpkin_stem":
			case "attached_melon_stem":
				return 0xE0C71C;
			case "lily_pad":
				return 0x208030;
			case "water":
			case "bubble_column":
				return 0x3F76E4;
			case "birch_leaves":
				return 0x80A755;
			case "spruce_leaves":
				return 0x619961;
			case "mangrove_leaves":
				return 0x92C648;
			default:
				if (name.endsWith("leaves") || name.equals("vine")) return 0x48B518;
				return 0x91BD59; // grass, ferns, sugar cane...
		}
	}

	private static int intProp(Map<String, String> props, String key, int fallback) {
		try {
			return Integer.parseInt(props.getOrDefault(key, Integer.toString(fallback)));
		} catch (NumberFormatException e) {
			return fallback;
		}
	}

	/**
	 * The bell's body is drawn by code in the game (a block entity), so its model has only the frame. These
	 * boxes copy the game's bell shape (a 6x7x6 body over an 8x2x8 lip) onto its own 32x32 bell texture.
	 */
	private static List<Element> bellBody() {
		String tex = "minecraft:entity/bell/bell_body";
		return List.of(
				box(new double[] {5, 6, 5}, new double[] {11, 13, 11}, tex, new double[][] {
						{6, 0, 9, 3}, {3, 0, 6, 3}, {3, 3, 6, 6.5}, {9, 3, 12, 6.5}, {0, 3, 3, 6.5}, {6, 3, 9, 6.5}}),
				box(new double[] {4, 4, 4}, new double[] {12, 6, 12}, tex, new double[][] {
						{8, 6.5, 12, 10.5}, {4, 6.5, 8, 10.5}, {4, 10.5, 8, 11.5}, {12, 10.5, 16, 11.5}, {0, 10.5, 4, 11.5},
						{8, 10.5, 12, 11.5}}));
	}

	/** A box with one texture; {@code uvs} per face in wire order (down, up, north, south, west, east). */
	private static Element box(double[] from, double[] to, String texture, double[][] uvs) {
		Map<String, ElementFace> faces = new java.util.LinkedHashMap<>();
		for (int i = 0; i < 6; i++) {
			faces.put(FACES[i], new ElementFace(texture, uvs[i], 0, -1, null));
		}
		return new Element(from, to, "y", 0, new double[] {8, 8, 8}, false, 0, 0, faces);
	}
	private static String assetPath(String id, String folder, String extension) {
		int colon = id.indexOf(':');
		String namespace = colon < 0 ? "minecraft" : id.substring(0, colon);
		return "assets/" + namespace + "/" + folder + "/" + id.substring(colon + 1) + extension;
	}

	private JsonObject json(String path) throws IOException {
		JsonObject cached = jsonCache.get(path);
		if (cached != null) {
			return cached;
		}
		byte[] data = resources.read(path);
		if (data == null) {
			return null;
		}
		JsonObject o = JsonParser.parseString(new String(data, StandardCharsets.UTF_8)).getAsJsonObject();
		jsonCache.put(path, o);
		return o;
	}

	// ---- where the files come from ----

	/** Tries each source in order; resource packs first, then the game. */
	public static Resources firstOf(List<Resources> sources) {
		return path -> {
			for (Resources r : sources) {
				byte[] data = r.read(path);
				if (data != null) {
					return data;
				}
			}
			return null;
		};
	}

	/** The game's own files on the class path (the client jar, when the mod runs inside a Minecraft client). */
	public static Resources classPath(ClassLoader loader) {
		return path -> {
			try (InputStream in = loader.getResourceAsStream(path)) {
				return in == null ? null : in.readAllBytes();
			}
		};
	}

	/** A resource pack or client jar (zip), or an unzipped resource pack folder. */
	public static Resources open(Path location) throws IOException {
		if (Files.isDirectory(location)) {
			return path -> {
				Path p = location.resolve(path);
				return Files.isRegularFile(p) ? Files.readAllBytes(p) : null;
			};
		}
		ZipFile zip = new ZipFile(location.toFile()); // kept open for the life of the server
		return path -> {
			ZipEntry e = zip.getEntry(path);
			if (e == null) return null;
			try (InputStream in = zip.getInputStream(e)) {
				return in.readAllBytes();
			}
		};
	}

	/** The library from config paths (resource packs, a client jar) plus the class path. Null if no textures at all. */
	public static TextureLibrary create(List<String> packs, ClassLoader loader, String minecraftVersion) {
		// order: configured packs, the game on the class path, then the launcher's client jar (a dedicated
		// server has no textures, but the launcher may be on the same PC)
		List<Resources> sources = new ArrayList<>();
		for (String pack : packs) {
			addLocation(sources, Path.of(pack));
		}
		sources.add(classPath(loader));
		Path launcherJar = launcherJar(minecraftVersion);
		if (launcherJar != null && Files.isRegularFile(launcherJar)) {
			addLocation(sources, launcherJar);
		}
		TextureLibrary library = new TextureLibrary(firstOf(sources));
		if (library.png("minecraft:block/stone") == null) {
			LOGGER.warn("Textures: none found (a dedicated server has no textures). Set textureSources in "
					+ "config/artable.json to your Minecraft client jar or a resource pack; viewers show flat colours.");
			return null;
		}
		return library;
	}

	private static void addLocation(List<Resources> sources, Path location) {
		try {
			sources.add(open(location));
			LOGGER.info("Textures: using {}", location);
		} catch (IOException | RuntimeException e) {
			LOGGER.warn("Textures: cannot open {}: {}", location, e.toString());
		}
	}

	/** {@code .minecraft/versions/<version>/<version>.jar} of the official launcher, or null. */
	private static Path launcherJar(String version) {
		String appData = System.getenv("APPDATA");
		Path root = appData != null ? Path.of(appData, ".minecraft")
				: System.getProperty("os.name", "").toLowerCase().contains("mac")
						? Path.of(System.getProperty("user.home"), "Library", "Application Support", "minecraft")
						: Path.of(System.getProperty("user.home"), ".minecraft");
		return version == null || version.isEmpty() ? null : root.resolve("versions").resolve(version).resolve(version + ".jar");
	}
}