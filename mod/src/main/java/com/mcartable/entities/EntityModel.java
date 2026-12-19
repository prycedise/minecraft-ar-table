package com.mcartable.entities;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;

import javax.imageio.ImageIO;
import java.awt.image.BufferedImage;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.util.List;
import java.util.Map;

/**
 * An entity's model as the game builds it (parts in a tree, each with boxes made of four-cornered faces),
 * in the game's model space: sixteenths of a block, y pointing down, the front towards -z. No game classes,
 * so it can be tested and encoded on any thread. See {@code entity_models} in docs/protocol.md.
 */
public final class EntityModel {
	private EntityModel() {}

	/** Viewer textures are 16x16; each face's part of the entity texture is scaled to this. */
	public static final int CROP_SIZE = 16;

	/** One face: four corners, each x, y, z (model units) and u, v (0-1 across the whole texture, v down). */
	public record Quad(float[] corners) {
		public Quad {
			if (corners.length != 20) {
				throw new IllegalArgumentException("a quad has 4 corners of 5 numbers");
			}
		}
	}

	/**
	 * A part: its pivot and rotation (radians, applied z, then y, then x, like the game) relative to its parent,
	 * its boxes (each a list of faces) and its children. {@code name} is the game's part name ("head").
	 */
	public record Part(String name, float[] pivot, float[] rotation, float[] scale, List<List<Quad>> cubes, List<Part> children) {}

	/**
	 * How the model sits on the entity, after the game's flip of model space: {@code offset} moves it in world
	 * blocks before the entity's turn (boats and minecarts float 0.375 up), {@code turn} is an extra turn in
	 * degrees about the vertical after it, and {@code lift} raises the model in blocks (living things: 1.501).
	 */
	public record Placement(float[] offset, float turn, float lift) {
		public static final Placement LIVING = new Placement(new float[3], 0, 1.501f);
	}

	/**
	 * The model as sent to viewers, cutting each face's part of {@code texturePng} out as its own 16x16
	 * texture (put into {@code crops}, named {@code <texture>#x,y,w,h}). Faces with no area are left out.
	 */
	public static JsonObject encode(Part root, Placement placement, String texture, byte[] texturePng,
			Map<String, byte[]> crops) throws IOException {
		BufferedImage image = ImageIO.read(new ByteArrayInputStream(texturePng));
		if (image == null) {
			throw new IOException("not a PNG: " + texture);
		}
		JsonObject o = new JsonObject();
		o.addProperty("texture", texture);
		JsonObject place = new JsonObject();
		if (placement.offset()[0] != 0 || placement.offset()[1] != 0 || placement.offset()[2] != 0) {
			place.add("offset", numbers(placement.offset()));
		}
		if (placement.turn() != 0) {
			place.addProperty("turn", placement.turn());
		}
		if (placement.lift() != 0) {
			place.addProperty("lift", placement.lift());
		}
		o.add("placement", place);
		JsonArray parts = new JsonArray();
		parts.add(encodePart(root, texture, image, crops));
		o.add("parts", parts);
		return o;
	}

	private static JsonObject encodePart(Part part, String texture, BufferedImage image, Map<String, byte[]> crops) throws IOException {
		JsonObject o = new JsonObject();
		o.addProperty("name", part.name());
		o.add("pivot", numbers(part.pivot()));
		if (part.rotation()[0] != 0 || part.rotation()[1] != 0 || part.rotation()[2] != 0) {
			o.add("rotation", numbers(part.rotation()));
		}
		if (part.scale()[0] != 1 || part.scale()[1] != 1 || part.scale()[2] != 1) {
			o.add("scale", numbers(part.scale()));
		}
		JsonArray cubes = new JsonArray();
		for (List<Quad> cube : part.cubes()) {
			JsonArray faces = new JsonArray();
			for (Quad q : cube) {
				JsonObject face = encodeQuad(q, texture, image, crops);
				if (face != null) {
					faces.add(face);
				}
			}
			if (!faces.isEmpty()) {
				cubes.add(faces);
			}
		}
		if (!cubes.isEmpty()) {
			o.add("cubes", cubes);
		}
		if (!part.children().isEmpty()) {
			JsonArray children = new JsonArray();
			for (Part child : part.children()) {
				children.add(encodePart(child, texture, image, crops));
			}
			o.add("children", children);
		}
		return o;
	}

	/** One face with its own cut-out texture, or null if it has no area on screen. */
	static JsonObject encodeQuad(Quad q, String texture, BufferedImage image, Map<String, byte[]> crops) throws IOException {
		float[] c = q.corners();
		if (area(c) < 1e-6) {
			return null;
		}
		int w = image.getWidth(), h = image.getHeight();
		double minU = Double.MAX_VALUE, minV = Double.MAX_VALUE, maxU = -Double.MAX_VALUE, maxV = -Double.MAX_VALUE;
		for (int i = 0; i < 4; i++) {
			minU = Math.min(minU, c[i * 5 + 3] * w);
			maxU = Math.max(maxU, c[i * 5 + 3] * w);
			minV = Math.min(minV, c[i * 5 + 4] * h);
			maxV = Math.max(maxV, c[i * 5 + 4] * h);
		}
		int x0 = clamp((int) Math.round(minU), 0, w - 1), y0 = clamp((int) Math.round(minV), 0, h - 1);
		int x1 = clamp((int) Math.round(maxU), x0 + 1, w), y1 = clamp((int) Math.round(maxV), y0 + 1, h);
		String name = texture + "#" + x0 + "," + y0 + "," + (x1 - x0) + "," + (y1 - y0);
		if (!crops.containsKey(name)) {
			crops.put(name, crop(image, x0, y0, x1 - x0, y1 - y0));
		}
		JsonArray corners = new JsonArray();
		for (int i = 0; i < 4; i++) {
			corners.add(round(c[i * 5]));
			corners.add(round(c[i * 5 + 1]));
			corners.add(round(c[i * 5 + 2]));
			// corners' texture position within the cut-out, 0-1
			corners.add(round((float) ((c[i * 5 + 3] * w - x0) / (x1 - x0))));
			corners.add(round((float) ((c[i * 5 + 4] * h - y0) / (y1 - y0))));
		}
		JsonObject o = new JsonObject();
		o.addProperty("texture", name);
		o.add("corners", corners);
		return o;
	}

	/** The rectangle of the image scaled (nearest texel) to {@link #CROP_SIZE} square, as a PNG. */
	static byte[] crop(BufferedImage image, int x, int y, int w, int h) throws IOException {
		BufferedImage out = new BufferedImage(CROP_SIZE, CROP_SIZE, BufferedImage.TYPE_INT_ARGB);
		for (int j = 0; j < CROP_SIZE; j++) {
			for (int i = 0; i < CROP_SIZE; i++) {
				int sx = x + Math.min(w - 1, (int) ((i + 0.5) * w / CROP_SIZE));
				int sy = y + Math.min(h - 1, (int) ((j + 0.5) * h / CROP_SIZE));
				out.setRGB(i, j, image.getRGB(sx, sy));
			}
		}
		ByteArrayOutputStream bytes = new ByteArrayOutputStream();
		ImageIO.write(out, "png", bytes);
		return bytes.toByteArray();
	}

	/** Area of the quad (two triangles), in model units squared. */
	private static double area(float[] c) {
		return triangle(c, 0, 1, 2) + triangle(c, 0, 2, 3);
	}

	private static double triangle(float[] c, int a, int b, int d) {
		double ux = c[b * 5] - c[a * 5], uy = c[b * 5 + 1] - c[a * 5 + 1], uz = c[b * 5 + 2] - c[a * 5 + 2];
		double vx = c[d * 5] - c[a * 5], vy = c[d * 5 + 1] - c[a * 5 + 1], vz = c[d * 5 + 2] - c[a * 5 + 2];
		double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
		return Math.sqrt(cx * cx + cy * cy + cz * cz) / 2;
	}

	private static int clamp(int v, int lo, int hi) {
		return Math.max(lo, Math.min(hi, v));
	}

	private static double round(float v) {
		return Math.round(v * 10000.0) / 10000.0;
	}

	private static JsonArray numbers(float[] values) {
		JsonArray a = new JsonArray();
		for (float v : values) {
			a.add(round(v));
		}
		return a;
	}
}
