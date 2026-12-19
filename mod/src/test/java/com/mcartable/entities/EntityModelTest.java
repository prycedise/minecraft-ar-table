package com.mcartable.entities;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;
import org.junit.jupiter.api.Test;

import javax.imageio.ImageIO;
import java.awt.image.BufferedImage;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

import static org.junit.jupiter.api.Assertions.*;

class EntityModelTest {
	/** A 64x32 texture, red on the left half and blue on the right. */
	private static byte[] texture() throws Exception {
		BufferedImage image = new BufferedImage(64, 32, BufferedImage.TYPE_INT_ARGB);
		for (int y = 0; y < 32; y++) {
			for (int x = 0; x < 64; x++) {
				image.setRGB(x, y, x < 32 ? 0xFFFF0000 : 0xFF0000FF);
			}
		}
		ByteArrayOutputStream out = new ByteArrayOutputStream();
		ImageIO.write(image, "png", out);
		return out.toByteArray();
	}

	/** A face from (0,0,0) to (8,8,0) showing texels x 32..40, y 8..16 (u, v as fractions). */
	private static EntityModel.Quad face(float z) {
		return new EntityModel.Quad(new float[] {
				8, 0, z, 32 / 64f, 8 / 32f,
				0, 0, z, 40 / 64f, 8 / 32f,
				0, 8, z, 40 / 64f, 16 / 32f,
				8, 8, z, 32 / 64f, 16 / 32f});
	}

	@Test
	void facesGetTheirOwnCutOutTexture() throws Exception {
		EntityModel.Quad flat = new EntityModel.Quad(new float[] { // no area: left out
				0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8, 0, 0, 0, 0, 8, 0, 0, 0});
		EntityModel.Part head = new EntityModel.Part("head", new float[] {0, 4, -6}, new float[] {0.5f, 0, 0},
				new float[] {1, 1, 1}, List.of(List.of(face(0), flat)), List.of());
		EntityModel.Part root = new EntityModel.Part("root", new float[3], new float[3], new float[] {1, 1, 1}, List.of(), List.of(head));
		Map<String, byte[]> crops = new HashMap<>();
		JsonObject model = EntityModel.encode(root, EntityModel.Placement.LIVING, "minecraft:textures/entity/test.png", texture(), crops);

		assertEquals(1.501, model.getAsJsonObject("placement").get("lift").getAsDouble(), 1e-6);
		JsonObject headJson = model.getAsJsonArray("parts").get(0).getAsJsonObject().getAsJsonArray("children").get(0).getAsJsonObject();
		assertEquals("head", headJson.get("name").getAsString());
		assertEquals(0.5, headJson.getAsJsonArray("rotation").get(0).getAsDouble(), 1e-6);
		JsonArray faces = headJson.getAsJsonArray("cubes").get(0).getAsJsonArray();
		assertEquals(1, faces.size(), "the face with no area is left out");
		JsonObject f = faces.get(0).getAsJsonObject();
		assertEquals("minecraft:textures/entity/test.png#32,8,8,8", f.get("texture").getAsString());
		JsonArray c = f.getAsJsonArray("corners");
		assertEquals(20, c.size());
		// first corner: position 8,0,0 and the top left of the cut-out; second: the top right
		assertEquals(8, c.get(0).getAsDouble(), 1e-6);
		assertEquals(0, c.get(3).getAsDouble(), 1e-6);
		assertEquals(1, c.get(8).getAsDouble(), 1e-6);

		BufferedImage crop = ImageIO.read(new ByteArrayInputStream(crops.get(f.get("texture").getAsString())));
		assertEquals(EntityModel.CROP_SIZE, crop.getWidth());
		assertEquals(EntityModel.CROP_SIZE, crop.getHeight());
		assertEquals(0xFF0000FF, crop.getRGB(0, 0), "texels from the right (blue) half");
		assertEquals(0xFF0000FF, crop.getRGB(15, 15));
	}

	@Test
	void sameRectangleIsCutOnce() throws Exception {
		EntityModel.Part part = new EntityModel.Part("body", new float[3], new float[3], new float[] {1, 1, 1},
				List.of(List.of(face(0), face(4))), List.of());
		Map<String, byte[]> crops = new HashMap<>();
		EntityModel.encode(part, new EntityModel.Placement(new float[] {0, 0.375f, 0}, 90, 0), "t", texture(), crops);
		assertEquals(1, crops.size());
	}
}
