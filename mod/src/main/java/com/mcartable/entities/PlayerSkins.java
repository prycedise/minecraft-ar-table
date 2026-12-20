package com.mcartable.entities;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import javax.imageio.ImageIO;
import java.awt.image.BufferedImage;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.time.Duration;
import java.util.ArrayList;
import java.util.Base64;
import java.util.HexFormat;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ConcurrentHashMap;
import java.util.function.Function;
import java.util.regex.Pattern;

/**
 * Players' skins on the game's player model, sent to viewers like the mobs' models (a look in
 * {@code entity_models}). The skin comes from the player's profile (downloaded from Mojang's texture server,
 * like the game does) or, without one (offline mode), is the default skin the game picks from the player's
 * id, read from the game files. No game classes, so it works on a dedicated server and in tests.
 */
public final class PlayerSkins {
	/** Look keys for players start with this. */
	public static final String PREFIX = "player/";

	/** Model part bits, as the game's {@code PlayerModelPart} masks (bit = its order; the cape is not drawn). */
	public static final int JACKET = 1 << 1, LEFT_SLEEVE = 1 << 2, RIGHT_SLEEVE = 1 << 3, LEFT_PANTS = 1 << 4,
			RIGHT_PANTS = 1 << 5, HAT = 1 << 6, ALL_LAYERS = JACKET | LEFT_SLEEVE | RIGHT_SLEEVE | LEFT_PANTS | RIGHT_PANTS | HAT;

	/** The game draws players at 15/16 size. */
	public static final float SCALE = 0.9375f;

	/** The 18 default skins in the game's order ({@code DefaultPlayerSkin}): slim ones first. */
	private static final String[] DEFAULT_NAMES = {"alex", "ari", "efe", "kai", "makena", "noor", "steve", "sunny", "zuri"};

	/** Only Mojang's texture server is asked for skins. */
	private static final Pattern SKIN_URL = Pattern.compile("^https?://textures\\.minecraft\\.net/texture/[0-9a-fA-F]{1,128}$");
	private static final int MAX_SKIN_BYTES = 1 << 20;

	/**
	 * Overlay layers (jacket, sleeves, trousers) stand out 0.25 pixels in the game; at table scale that is
	 * about 0.3 mm and flickers against the skin under it on the headset, so they stand out a little more.
	 */
	static final float LAYER_GROW = 0.35f;
	static final float HAT_GROW = 0.5f;

	/** A profile's skin: where it is and whether it is for the slim (3 pixel) arms. */
	public record ProfileSkin(String url, boolean slim) {}

	/** A skin ready to send: its PNG (64x64, as the game prepares it) and texture name. */
	private record Prepared(String texture, byte[] png, boolean slim) {}

	private final Function<String, byte[]> gameTextures;
	private final Function<String, CompletableFuture<byte[]>> download;
	private final Map<String, CompletableFuture<byte[]>> downloads = new ConcurrentHashMap<>();
	/** By source (a URL, or a default texture name, plus the arm width): the prepared skin, or a failure. */
	private final Map<String, Prepared> prepared = new ConcurrentHashMap<>();
	private final Map<String, Prepared> byHash = new ConcurrentHashMap<>();
	private final Map<String, EntityLooks.Encoded> encoded = new ConcurrentHashMap<>();
	private static final Prepared FAILED = new Prepared("", new byte[0], false);

	/**
	 * @param gameTextures reads a texture from the game files ({@code minecraft:entity/player/wide/steve}), or
	 *                     returns null
	 * @param download     fetches a skin URL (already checked to be on Mojang's texture server)
	 */
	public PlayerSkins(Function<String, byte[]> gameTextures, Function<String, CompletableFuture<byte[]>> download) {
		this.gameTextures = gameTextures;
		this.download = download;
	}

	/** Downloads skins over HTTPS with Java's own client. */
	public static PlayerSkins withHttp(Function<String, byte[]> gameTextures) {
		HttpClient client = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(10))
				.followRedirects(HttpClient.Redirect.NEVER).build();
		return new PlayerSkins(gameTextures, url -> client.sendAsync(
						HttpRequest.newBuilder(URI.create(url)).timeout(Duration.ofSeconds(15)).GET().build(),
						HttpResponse.BodyHandlers.ofByteArray())
				.thenApply(r -> r.statusCode() == 200 && r.body().length <= MAX_SKIN_BYTES ? r.body() : null));
	}

	/**
	 * The look key for a player: their own skin once it is downloaded (the default one until then, or if it
	 * cannot be had), with the overlay layers in {@code layers} (bits as {@link #HAT}). Null if not even the
	 * default skin can be read (no game files: viewers draw coloured boxes). Server thread; never blocks.
	 */
	public String lookOf(UUID id, String texturesProperty, int layers) {
		ProfileSkin own = profileSkin(texturesProperty);
		Prepared skin = null;
		if (own != null) {
			String url = own.url().replaceFirst("^http://", "https://");
			CompletableFuture<byte[]> f = downloads.computeIfAbsent(url, u -> {
				try {
					return download.apply(u).exceptionally(e -> null);
				} catch (RuntimeException e) {
					return CompletableFuture.completedFuture(null);
				}
			});
			if (f.isDone()) {
				skin = prepare(url + (own.slim() ? "#slim" : ""), () -> f.getNow(null), own.slim());
			}
		}
		if (skin == null) {
			int index = defaultIndex(id);
			String texture = defaultTexture(index);
			skin = prepare(texture, () -> gameTextures.apply(texture), index < DEFAULT_NAMES.length);
		}
		if (skin == null) {
			return null;
		}
		return PREFIX + skin.texture().substring("skin/".length()) + (skin.slim() ? "/slim/" : "/wide/") + (layers & ALL_LAYERS);
	}

	/** The model for a key from {@link #lookOf}, or null. Any thread. */
	public EntityLooks.Encoded model(String key) {
		EntityLooks.Encoded cached = encoded.get(key);
		if (cached != null) {
			return cached;
		}
		String[] parts = key.startsWith(PREFIX) ? key.substring(PREFIX.length()).split("/") : new String[0];
		if (parts.length != 3) {
			return null;
		}
		Prepared skin = byHash.get(parts[0]);
		if (skin == null) {
			return null;
		}
		int layers;
		try {
			layers = Integer.parseInt(parts[2]);
		} catch (NumberFormatException e) {
			return null;
		}
		try {
			Map<String, byte[]> crops = new java.util.LinkedHashMap<>();
			JsonObject model = EntityModel.encode(model(parts[1].equals("slim"), layers), EntityModel.Placement.LIVING,
					skin.texture(), skin.png(), crops);
			EntityLooks.Encoded e = new EntityLooks.Encoded(model, crops);
			encoded.put(key, e);
			return e;
		} catch (IOException e) {
			return null;
		}
	}

	private Prepared prepare(String source, java.util.function.Supplier<byte[]> png, boolean slim) {
		Prepared p = prepared.get(source);
		if (p == null) {
			p = FAILED;
			try {
				byte[] data = png.get();
				BufferedImage image = data == null ? null : ImageIO.read(new ByteArrayInputStream(data));
				BufferedImage skin = image == null ? null : normalize(image);
				if (skin != null) {
					ByteArrayOutputStream bytes = new ByteArrayOutputStream();
					ImageIO.write(skin, "png", bytes);
					byte[] out = bytes.toByteArray();
					String hash = sha1(out).substring(0, 16);
					p = new Prepared("skin/" + hash, out, slim);
					byHash.putIfAbsent(hash, p);
				}
			} catch (IOException | RuntimeException e) {
				p = FAILED;
			}
			prepared.put(source, p);
		}
		return p == FAILED ? null : p;
	}

	// ---- pure helpers ----

	/** The skin in a profile's {@code textures} property (base64 JSON), if it is on Mojang's texture server. */
	public static ProfileSkin profileSkin(String texturesProperty) {
		if (texturesProperty == null || texturesProperty.isEmpty()) {
			return null;
		}
		try {
			String json = new String(Base64.getDecoder().decode(texturesProperty), StandardCharsets.UTF_8);
			JsonObject textures = JsonParser.parseString(json).getAsJsonObject().getAsJsonObject("textures");
			JsonObject skin = textures == null ? null : textures.getAsJsonObject("SKIN");
			JsonElement url = skin == null ? null : skin.get("url");
			if (url == null || !url.isJsonPrimitive() || !SKIN_URL.matcher(url.getAsString()).matches()) {
				return null;
			}
			JsonObject meta = skin.getAsJsonObject("metadata");
			boolean slim = meta != null && meta.has("model") && "slim".equals(meta.get("model").getAsString());
			return new ProfileSkin(url.getAsString(), slim);
		} catch (RuntimeException e) {
			return null;
		}
	}

	/** Which of the 18 default skins the game gives a player without one. */
	public static int defaultIndex(UUID id) {
		return Math.floorMod(id.hashCode(), DEFAULT_NAMES.length * 2);
	}

	/** The default skin's texture name; the first nine are slim. */
	public static String defaultTexture(int index) {
		return "minecraft:entity/player/" + (index < DEFAULT_NAMES.length ? "slim/" : "wide/") + DEFAULT_NAMES[index % DEFAULT_NAMES.length];
	}

	/**
	 * The skin as the game prepares it: 64x64, old 64x32 skins given left arm and leg copied from the right
	 * ones, and the base layer made opaque (only the overlay layers can be see-through). Null if the size is
	 * not a skin's.
	 */
	public static BufferedImage normalize(BufferedImage in) {
		int w = in.getWidth(), h = in.getHeight();
		if (w != 64 || (h != 32 && h != 64)) {
			return null;
		}
		boolean legacy = h == 32;
		BufferedImage out = new BufferedImage(64, 64, BufferedImage.TYPE_INT_ARGB);
		for (int y = 0; y < h; y++) {
			for (int x = 0; x < 64; x++) {
				out.setRGB(x, y, in.getRGB(x, y));
			}
		}
		if (legacy) {
			// the game's processLegacySkin: each face of the right arm and leg, mirrored, as the left one
			int[][] copies = {
					{4, 16, 16, 32, 4, 4}, {8, 16, 16, 32, 4, 4}, {0, 20, 24, 32, 4, 12}, {4, 20, 16, 32, 4, 12},
					{8, 20, 8, 32, 4, 12}, {12, 20, 16, 32, 4, 12}, {44, 16, -8, 32, 4, 4}, {48, 16, -8, 32, 4, 4},
					{40, 20, 0, 32, 4, 12}, {44, 20, -8, 32, 4, 12}, {48, 20, -16, 32, 4, 12}, {52, 20, -8, 32, 4, 12},
			};
			for (int[] c : copies) {
				for (int j = 0; j < c[5]; j++) {
					for (int i = 0; i < c[4]; i++) {
						out.setRGB(c[0] + c[2] + (c[4] - 1 - i), c[1] + c[3] + j, out.getRGB(c[0] + i, c[1] + j));
					}
				}
			}
			notchHack(out, 32, 0, 64, 32);
		}
		opaque(out, 0, 0, 32, 16);
		opaque(out, 0, 16, 64, 32);
		opaque(out, 16, 48, 48, 64);
		return out;
	}

	private static void opaque(BufferedImage image, int x0, int y0, int x1, int y1) {
		for (int y = y0; y < y1; y++) {
			for (int x = x0; x < x1; x++) {
				image.setRGB(x, y, image.getRGB(x, y) | 0xFF000000);
			}
		}
	}

	/** Old skins with a hat area that is wholly opaque meant no hat: clear it, as the game does. */
	private static void notchHack(BufferedImage image, int x0, int y0, int x1, int y1) {
		for (int y = y0; y < y1; y++) {
			for (int x = x0; x < x1; x++) {
				if ((image.getRGB(x, y) >>> 24) < 128) {
					return;
				}
			}
		}
		for (int y = y0; y < y1; y++) {
			for (int x = x0; x < x1; x++) {
				image.setRGB(x, y, image.getRGB(x, y) & 0x00FFFFFF);
			}
		}
	}

	/**
	 * The game's player model ({@code PlayerModel}): parts named as the game names them, in its model space,
	 * with the overlay layers in {@code layers} as children of the parts they cover.
	 */
	public static EntityModel.Part model(boolean slim, int layers) {
		float armW = slim ? 3 : 4;
		List<EntityModel.Part> children = new ArrayList<>();
		children.add(part("head", 0, 0, 0, cube(0, 0, -4, -8, -4, 8, 8, 8, 0),
				(layers & HAT) != 0 ? part("hat", 0, 0, 0, cube(32, 0, -4, -8, -4, 8, 8, 8, HAT_GROW)) : null));
		children.add(part("body", 0, 0, 0, cube(16, 16, -4, 0, -2, 8, 12, 4, 0),
				(layers & JACKET) != 0 ? part("jacket", 0, 0, 0, cube(16, 32, -4, 0, -2, 8, 12, 4, LAYER_GROW)) : null));
		float rightX = slim ? -2 : -3;
		children.add(part("right_arm", -5, 2, 0, cube(40, 16, rightX, -2, -2, armW, 12, 4, 0),
				(layers & RIGHT_SLEEVE) != 0 ? part("right_sleeve", 0, 0, 0, cube(40, 32, rightX, -2, -2, armW, 12, 4, LAYER_GROW)) : null));
		children.add(part("left_arm", 5, 2, 0, cube(32, 48, -1, -2, -2, armW, 12, 4, 0),
				(layers & LEFT_SLEEVE) != 0 ? part("left_sleeve", 0, 0, 0, cube(48, 48, -1, -2, -2, armW, 12, 4, LAYER_GROW)) : null));
		children.add(part("right_leg", -1.9f, 12, 0, cube(0, 16, -2, 0, -2, 4, 12, 4, 0),
				(layers & RIGHT_PANTS) != 0 ? part("right_pants", 0, 0, 0, cube(0, 32, -2, 0, -2, 4, 12, 4, LAYER_GROW)) : null));
		children.add(part("left_leg", 1.9f, 12, 0, cube(16, 48, -2, 0, -2, 4, 12, 4, 0),
				(layers & LEFT_PANTS) != 0 ? part("left_pants", 0, 0, 0, cube(0, 48, -2, 0, -2, 4, 12, 4, LAYER_GROW)) : null));
		return new EntityModel.Part("root", new float[3], new float[3], new float[] {1, 1, 1}, List.of(), children);
	}

	private static EntityModel.Part part(String name, float px, float py, float pz, List<EntityModel.Quad> cube) {
		return part(name, px, py, pz, cube, null);
	}

	private static EntityModel.Part part(String name, float px, float py, float pz, List<EntityModel.Quad> cube, EntityModel.Part child) {
		return new EntityModel.Part(name, new float[] {px, py, pz}, new float[3], new float[] {1, 1, 1}, List.of(cube),
				child == null ? List.of() : List.of(child));
	}

	/**
	 * One box as the game's {@code ModelPart.Cube} builds it on a 64x64 texture: the same corners in the same
	 * order with the same texture corners, so the viewer treats it exactly like a model read from the game.
	 */
	static List<EntityModel.Quad> cube(int u, int v, float x, float y, float z, float dx, float dy, float dz, float grow) {
		float x0 = x - grow, y0 = y - grow, z0 = z - grow, x1 = x + dx + grow, y1 = y + dy + grow, z1 = z + dz + grow;
		float[][] p = {
				{x0, y0, z0}, {x1, y0, z0}, {x1, y1, z0}, {x0, y1, z0},
				{x0, y0, z1}, {x1, y0, z1}, {x1, y1, z1}, {x0, y1, z1},
		};
		float ua = u, ub = u + dz, uc = u + dz + dx, ud = u + dz + dx + dx, ue = u + dz + dx + dz, uf = u + dz + dx + dz + dx;
		float va = v, vb = v + dz, vc = v + dz + dy;
		List<EntityModel.Quad> faces = new ArrayList<>(6);
		faces.add(face(p, new int[] {5, 4, 0, 1}, ub, va, uc, vb)); // down (the top, in the game's y-down space)
		faces.add(face(p, new int[] {2, 3, 7, 6}, uc, vb, ud, va)); // up
		faces.add(face(p, new int[] {0, 4, 7, 3}, ua, vb, ub, vc)); // west
		faces.add(face(p, new int[] {1, 0, 3, 2}, ub, vb, uc, vc)); // north (the front)
		faces.add(face(p, new int[] {5, 1, 2, 6}, uc, vb, ue, vc)); // east
		faces.add(face(p, new int[] {4, 5, 6, 7}, ue, vb, uf, vc)); // south
		return faces;
	}

	/** Like the game's {@code Polygon}: corners get (u2, v1), (u1, v1), (u1, v2), (u2, v2). */
	private static EntityModel.Quad face(float[][] p, int[] corners, float u1, float v1, float u2, float v2) {
		float[][] uv = {{u2, v1}, {u1, v1}, {u1, v2}, {u2, v2}};
		float[] c = new float[20];
		for (int i = 0; i < 4; i++) {
			float[] q = p[corners[i]];
			c[i * 5] = q[0];
			c[i * 5 + 1] = q[1];
			c[i * 5 + 2] = q[2];
			c[i * 5 + 3] = uv[i][0] / 64f;
			c[i * 5 + 4] = uv[i][1] / 64f;
		}
		return new EntityModel.Quad(c);
	}

	private static String sha1(byte[] data) {
		try {
			return HexFormat.of().formatHex(MessageDigest.getInstance("SHA-1").digest(data));
		} catch (NoSuchAlgorithmException e) {
			throw new IllegalStateException(e);
		}
	}
}
