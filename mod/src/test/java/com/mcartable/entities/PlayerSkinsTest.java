package com.mcartable.entities;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;
import org.junit.jupiter.api.Test;

import javax.imageio.ImageIO;
import java.awt.image.BufferedImage;
import java.io.ByteArrayOutputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;

import static org.junit.jupiter.api.Assertions.*;

class PlayerSkinsTest {
	private static byte[] png(BufferedImage image) throws Exception {
		ByteArrayOutputStream out = new ByteArrayOutputStream();
		ImageIO.write(image, "png", out);
		return out.toByteArray();
	}

	private static BufferedImage filled(int w, int h, int argb) {
		BufferedImage image = new BufferedImage(w, h, BufferedImage.TYPE_INT_ARGB);
		for (int y = 0; y < h; y++) {
			for (int x = 0; x < w; x++) {
				image.setRGB(x, y, argb);
			}
		}
		return image;
	}

	private static String property(String url, boolean slim) {
		String json = "{\"textures\":{\"SKIN\":{\"url\":\"" + url + "\"" + (slim ? ",\"metadata\":{\"model\":\"slim\"}" : "") + "}}}";
		return Base64.getEncoder().encodeToString(json.getBytes(StandardCharsets.UTF_8));
	}

	@Test
	void readsTheProfileSkinOnlyFromMojang() {
		var skin = PlayerSkins.profileSkin(property("http://textures.minecraft.net/texture/abc123", true));
		assertEquals("http://textures.minecraft.net/texture/abc123", skin.url());
		assertTrue(skin.slim());
		assertFalse(PlayerSkins.profileSkin(property("https://textures.minecraft.net/texture/ff", false)).slim());
		assertNull(PlayerSkins.profileSkin(property("https://example.com/texture/abc", false)));
		assertNull(PlayerSkins.profileSkin(property("http://textures.minecraft.net/texture/../x", false)));
		assertNull(PlayerSkins.profileSkin("not base64!"));
		assertNull(PlayerSkins.profileSkin(null));
	}

	@Test
	void defaultSkinFollowsTheGame() {
		UUID id = UUID.fromString("069a79f4-44e9-4726-a5be-fca90e38aaf5");
		int index = Math.floorMod(id.hashCode(), 18);
		assertEquals(index, PlayerSkins.defaultIndex(id));
		assertEquals("minecraft:entity/player/slim/alex", PlayerSkins.defaultTexture(0));
		assertEquals("minecraft:entity/player/slim/steve", PlayerSkins.defaultTexture(6));
		assertEquals("minecraft:entity/player/wide/steve", PlayerSkins.defaultTexture(15));
		assertEquals("minecraft:entity/player/wide/zuri", PlayerSkins.defaultTexture(17));
	}

	@Test
	void oldSkinsGetALeftArmAndLegAndAnOpaqueBase() {
		BufferedImage old = filled(64, 32, 0x00000000);
		old.setRGB(0, 20, 0xFF112233);  // right leg, outer side, top left texel
		old.setRGB(44, 20, 0xFF445566); // right arm, front, top left texel
		BufferedImage skin = PlayerSkins.normalize(old);
		assertEquals(64, skin.getHeight());
		// right leg face at (0,20) 4 wide goes to (24,52), mirrored: its left texel ends up at the right
		assertEquals(0xFF112233, skin.getRGB(27, 52));
		// right arm front (44,20) goes to (36,52), mirrored
		assertEquals(0xFF445566, skin.getRGB(39, 52));
		// base layer opaque, hat area (all see-through) left see-through
		assertEquals(0xFF, skin.getRGB(10, 10) >>> 24);
		assertEquals(0, skin.getRGB(40, 10) >>> 24);
		assertNull(PlayerSkins.normalize(filled(32, 32, 0)));
	}

	@Test
	void modelMatchesTheGameLayout() {
		EntityModel.Part root = PlayerSkins.model(true, PlayerSkins.HAT);
		List<String> names = new ArrayList<>();
		for (EntityModel.Part p : root.children()) {
			names.add(p.name());
		}
		assertEquals(List.of("head", "body", "right_arm", "left_arm", "right_leg", "left_leg"), names);
		EntityModel.Part head = root.children().get(0);
		assertEquals("hat", head.children().get(0).name());
		assertTrue(root.children().get(1).children().isEmpty(), "jacket hidden");
		// slim arms are 3 pixels wide
		EntityModel.Quad north = root.children().get(2).cubes().get(0).get(3);
		float[] c = north.corners();
		assertEquals(3f, Math.abs(c[0] - c[5]), 1e-6);
		// the head's front shows texels 8..16 x 8..16, corner 0 at (u2, v1) like the game
		float[] face = head.cubes().get(0).get(3).corners();
		assertEquals(16 / 64f, face[3], 1e-6);
		assertEquals(8 / 64f, face[4], 1e-6);
		assertEquals(8 / 64f, face[8], 1e-6);
		assertEquals(16 / 64f, face[14], 1e-6);
		// front corners are at z = -4, its first corner at max x
		assertEquals(4f, face[0], 1e-6);
		assertEquals(-4f, face[2], 1e-6);
	}

	@Test
	void downloadsTheSkinThenSendsItsModel() throws Exception {
		BufferedImage own = filled(64, 64, 0xFF00FF00);
		byte[] ownPng = png(own);
		byte[] steve = png(filled(64, 64, 0xFFFF0000));
		CompletableFuture<byte[]> pending = new CompletableFuture<>();
		List<String> asked = new ArrayList<>();
		PlayerSkins skins = new PlayerSkins(t -> t.startsWith("minecraft:entity/player/") ? steve : null, url -> {
			asked.add(url);
			return pending;
		});
		UUID id = UUID.randomUUID();
		String prop = property("http://textures.minecraft.net/texture/0abc", false);
		String first = skins.lookOf(id, prop, PlayerSkins.ALL_LAYERS);
		assertNotNull(first, "default skin while downloading");
		assertEquals(List.of("https://textures.minecraft.net/texture/0abc"), asked);
		pending.complete(ownPng);
		String look = skins.lookOf(id, prop, PlayerSkins.ALL_LAYERS);
		assertNotEquals(first, look);
		assertTrue(look.startsWith(PlayerSkins.PREFIX) && look.contains("/wide/"));
		assertEquals(1, asked.size(), "downloaded once");

		EntityLooks.Encoded e = skins.model(look);
		assertNotNull(e);
		JsonObject root = e.model().getAsJsonArray("parts").get(0).getAsJsonObject();
		JsonArray children = root.getAsJsonArray("children");
		assertEquals(6, children.size());
		assertFalse(e.textures().isEmpty());
		assertTrue(e.textures().keySet().iterator().next().startsWith("skin/"));
		assertNull(skins.model("player/unknown/wide/0"));
	}

	@Test
	void failedDownloadKeepsTheDefault() {
		byte[] steve;
		try {
			steve = png(filled(64, 64, 0xFFFF0000));
		} catch (Exception e) {
			throw new AssertionError(e);
		}
		PlayerSkins skins = new PlayerSkins(t -> steve, url -> CompletableFuture.failedFuture(new java.io.IOException("offline")));
		UUID id = UUID.randomUUID();
		String look = skins.lookOf(id, property("https://textures.minecraft.net/texture/12", true), 0);
		assertEquals(skins.lookOf(id, null, 0), look);
		PlayerSkins none = new PlayerSkins(t -> null, url -> CompletableFuture.completedFuture(null));
		assertNull(none.lookOf(id, null, 0));
	}
}
