package com.mcartable.textures;

import static org.junit.jupiter.api.Assertions.*;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.Test;

/** Uses tiny hand-written models in the game's format; no game files are needed. */
class TextureLibraryTest {
	private static final String CUBE = "{\"elements\":[{\"from\":[0,0,0],\"to\":[16,16,16],\"faces\":{"
			+ "\"down\":{\"texture\":\"#down\"},\"up\":{\"texture\":\"#up\"},\"north\":{\"texture\":\"#north\"},"
			+ "\"south\":{\"texture\":\"#south\"},\"west\":{\"texture\":\"#west\"},\"east\":{\"texture\":\"#east\"}}}]}";

	private final Map<String, String> files = new HashMap<>();
	private final TextureLibrary library = new TextureLibrary(path -> {
		if (path.endsWith(".png")) {
			return path.contains("missing") ? null : new byte[] {1, 2, 3};
		}
		String s = files.get(path);
		return s == null ? null : s.getBytes(StandardCharsets.UTF_8);
	});

	TextureLibraryTest() {
		model("cube", CUBE);
		model("cube_all", "{\"parent\":\"block/cube\",\"textures\":{\"particle\":\"#all\",\"down\":\"#all\",\"up\":\"#all\","
				+ "\"north\":\"#all\",\"south\":\"#all\",\"west\":\"#all\",\"east\":\"#all\"}}");
		model("cube_column", "{\"parent\":\"block/cube\",\"textures\":{\"down\":\"#end\",\"up\":\"#end\",\"north\":\"#side\","
				+ "\"south\":\"#side\",\"west\":\"#side\",\"east\":\"#side\"}}");
		model("cube_orientable", "{\"parent\":\"block/cube\",\"textures\":{\"down\":\"#top\",\"up\":\"#top\",\"north\":\"#front\","
				+ "\"south\":\"#side\",\"west\":\"#side\",\"east\":\"#side\"}}");

		blockstate("stone", "{\"variants\":{\"\":{\"model\":\"minecraft:block/stone\"}}}");
		model("stone", "{\"parent\":\"block/cube_all\",\"textures\":{\"all\":\"block/stone\"}}");

		blockstate("oak_log", "{\"variants\":{\"axis=x\":{\"model\":\"minecraft:block/oak_log\",\"x\":90,\"y\":90},"
				+ "\"axis=y\":{\"model\":\"minecraft:block/oak_log\"},\"axis=z\":{\"model\":\"minecraft:block/oak_log\",\"x\":90}}}");
		model("oak_log", "{\"parent\":\"block/cube_column\",\"textures\":{\"end\":\"block/oak_log_top\",\"side\":\"block/oak_log\"}}");

		blockstate("furnace", "{\"variants\":{\"facing=east,lit=false\":{\"model\":\"minecraft:block/furnace\",\"y\":90},"
				+ "\"facing=north,lit=false\":{\"model\":\"minecraft:block/furnace\"}}}");
		model("furnace", "{\"parent\":\"block/cube_orientable\",\"textures\":{\"top\":\"block/furnace_top\","
				+ "\"front\":\"block/furnace_front\",\"side\":\"block/furnace_side\"}}");

		blockstate("oak_leaves", "{\"variants\":{\"\":{\"model\":\"minecraft:block/oak_leaves\"}}}");
		model("oak_leaves", "{\"textures\":{\"all\":\"block/oak_leaves\"},\"elements\":[{\"from\":[0,0,0],\"to\":[16,16,16],\"faces\":{"
				+ "\"down\":{\"texture\":\"#all\",\"tintindex\":0},\"up\":{\"texture\":\"#all\",\"tintindex\":0},"
				+ "\"north\":{\"texture\":\"#all\",\"tintindex\":0},\"south\":{\"texture\":\"#all\",\"tintindex\":0},"
				+ "\"west\":{\"texture\":\"#all\",\"tintindex\":0},\"east\":{\"texture\":\"#all\",\"tintindex\":0}}}]}");

		blockstate("water", "{\"variants\":{\"\":{\"model\":\"minecraft:block/water\"}}}");
		model("water", "{\"textures\":{\"particle\":\"block/water_still\"}}");

		blockstate("torch", "{\"variants\":{\"\":{\"model\":\"minecraft:block/torch\"}}}");
		model("torch", "{\"textures\":{\"torch\":\"block/torch\"},\"elements\":[{\"from\":[7,0,7],\"to\":[9,10,9],"
				+ "\"faces\":{\"up\":{\"texture\":\"#torch\"}}}]}");

		blockstate("broken", "{\"variants\":{\"\":{\"model\":\"minecraft:block/broken\"}}}");
		model("broken", "{\"parent\":\"block/cube_all\",\"textures\":{\"all\":\"block/missing\"}}");
	}

	private void model(String name, String json) {
		files.put("assets/minecraft/models/block/" + name + ".json", json);
	}

	private void blockstate(String name, String json) {
		files.put("assets/minecraft/blockstates/" + name + ".json", json);
	}

	private static List<String> textures(TextureLibrary.Face[] faces) {
		return java.util.Arrays.stream(faces).map(TextureLibrary.Face::texture).toList();
	}

	@Test
	void plainCube() {
		TextureLibrary.Face[] faces = library.faces("minecraft:stone");
		assertNotNull(faces);
		for (TextureLibrary.Face f : faces) {
			assertEquals(new TextureLibrary.Face("minecraft:block/stone", 0, -1), f);
		}
		assertArrayEquals(new byte[] {1, 2, 3}, library.png("minecraft:block/stone"));
	}

	@Test
	void logEndsFollowTheAxis() {
		String end = "minecraft:block/oak_log_top", side = "minecraft:block/oak_log";
		// order: down, up, north, south, west, east
		assertEquals(List.of(end, end, side, side, side, side), textures(library.faces("minecraft:oak_log[axis=y]")));
		assertEquals(List.of(side, side, end, end, side, side), textures(library.faces("minecraft:oak_log[axis=z]")));
		assertEquals(List.of(side, side, side, side, end, end), textures(library.faces("minecraft:oak_log[axis=x]")));
		// lying down, the bark on top runs along the log: a quarter turn compared with standing up
		TextureLibrary.Face[] lying = library.faces("minecraft:oak_log[axis=x]");
		assertEquals(1, Math.floorMod(lying[1].rotation(), 2));
	}

	@Test
	void furnaceFrontFacesWhereTheStateSays() {
		String front = "minecraft:block/furnace_front";
		assertEquals(front, library.faces("minecraft:furnace[facing=north,lit=false]")[2].texture());
		TextureLibrary.Face[] east = library.faces("minecraft:furnace[lit=false,facing=east]"); // property order does not matter
		assertEquals(front, east[5].texture());
		assertNotEquals(front, east[2].texture());
	}

	@Test
	void tintsAndFallbacks() {
		assertEquals(0x48B518, library.faces("minecraft:oak_leaves")[0].tint());
		TextureLibrary.Face[] water = library.faces("minecraft:water[level=0]");
		assertEquals("minecraft:block/water_still", water[1].texture());
		assertEquals(0x3F76E4, water[1].tint());
		// not a cube: drawn from its model's boxes instead
		assertNull(library.faces("minecraft:torch"));
		TextureLibrary.Model torch = library.model("minecraft:torch");
		assertEquals(1, torch.elements().size());
		TextureLibrary.Element stick = torch.elements().get(0);
		assertArrayEquals(new double[] {7, 0, 7}, stick.from());
		// no uv given: the game's default is the box's extent on that face
		assertArrayEquals(new double[] {7, 7, 9, 9}, stick.faces().get("up").uv());
		assertNull(library.faces("minecraft:no_such_block"));
		assertNull(library.png("minecraft:block/missing"));
	}

	@Test
	void rotationMatchesTheGame() {
		assertArrayEquals(new int[] {0, 0, -1}, TextureLibrary.rotate(new int[] {0, 1, 0}, 90, 0)); // up -> north
		assertArrayEquals(new int[] {1, 0, 0}, TextureLibrary.rotate(new int[] {0, 0, -1}, 0, 90)); // north -> east
		assertArrayEquals(new int[] {0, 1, 0}, TextureLibrary.rotate(new int[] {0, 1, 0}, 0, 270));
		for (int face = 0; face < 6; face++) {
			assertEquals(0, TextureLibrary.rotationSteps(face < 2 ? new int[] {0, 0, face == 0 ? 1 : -1} : new int[] {0, 1, 0}, face));
		}
	}

	@Test
	void blockTexturesMessage() throws Exception {
		String msg = Protocol.blockTextures(
				Map.of("minecraft:grass_block", List.of(new Protocol.FaceTexture("minecraft:block/dirt", 0, -1),
						new Protocol.FaceTexture("minecraft:block/grass_block_top", 3, 0x91BD59))),
				Map.of("minecraft:block/dirt", new byte[] {(byte) 0x89, 'P', 'N', 'G'}));
		JsonObject o = Protocol.parse(msg);
		assertEquals("block_textures", Protocol.type(o));
		assertEquals("iVBORw==", o.getAsJsonObject("textures").get("minecraft:block/dirt").getAsString());
		var faces = o.getAsJsonObject("blocks").getAsJsonArray("minecraft:grass_block");
		assertEquals(2, faces.get(0).getAsJsonArray().size()); // no tint
		assertEquals(3, faces.get(1).getAsJsonArray().get(1).getAsInt());
		assertEquals("#91bd59", faces.get(1).getAsJsonArray().get(2).getAsString());
	}

	@Test
	void stateTints() {
		assertEquals(0xFF3319 & 0xFF0000, TextureLibrary.tintFor("minecraft:redstone_wire", Map.of("power", "15")) & 0xFF0000);
		assertEquals(0x4D0000, TextureLibrary.tintFor("minecraft:redstone_wire", Map.of("power", "0")));
		assertEquals(0x00FF00, TextureLibrary.tintFor("minecraft:melon_stem", Map.of("age", "0")));
		assertEquals(0x91BD59, TextureLibrary.tintFor("minecraft:short_grass"));
	}

	@Test
	void multipartConditions() {
		Map<String, String> props = Map.of("north", "true", "east", "low", "up", "false");
		assertTrue(TextureLibrary.when(com.google.gson.JsonParser.parseString("{\"north\":\"true\"}").getAsJsonObject(), props));
		assertTrue(TextureLibrary.when(com.google.gson.JsonParser.parseString("{\"east\":\"low|tall\"}").getAsJsonObject(), props));
		assertFalse(TextureLibrary.when(com.google.gson.JsonParser.parseString("{\"north\":\"true\",\"up\":\"true\"}").getAsJsonObject(), props));
		assertTrue(TextureLibrary.when(com.google.gson.JsonParser.parseString("{\"OR\":[{\"up\":\"true\"},{\"east\":\"low\"}]}").getAsJsonObject(), props));
		assertFalse(TextureLibrary.when(com.google.gson.JsonParser.parseString("{\"AND\":[{\"up\":\"true\"},{\"east\":\"low\"}]}").getAsJsonObject(), props));
	}
	/** Against the real game files when they are on the test class path (they are in this Loom setup). */
	@Test
	void realGameFiles() {
		TextureLibrary real = new TextureLibrary(TextureLibrary.classPath(getClass().getClassLoader()));
		org.junit.jupiter.api.Assumptions.assumeTrue(real.png("minecraft:block/stone") != null, "no game assets on the class path");
		for (String state : List.of("minecraft:stone", "minecraft:grass_block[snowy=false]", "minecraft:oak_log[axis=z]",
				"minecraft:oak_planks", "minecraft:glass", "minecraft:oak_leaves[distance=7,persistent=true,waterlogged=false]",
				"minecraft:water[level=0]", "minecraft:furnace[facing=west,lit=true]", "minecraft:bricks", "minecraft:sand")) {
			TextureLibrary.Face[] faces = real.faces(state);
			assertNotNull(faces, state);
			for (TextureLibrary.Face f : faces) {
				assertNotNull(real.png(f.texture()), state + " -> " + f.texture());
			}
		}
		TextureLibrary.Face[] grass = real.faces("minecraft:grass_block[snowy=false]");
		assertEquals("minecraft:block/grass_block_top", grass[1].texture());
		assertEquals(0x91BD59, grass[1].tint());
		assertEquals("minecraft:block/dirt", grass[0].texture());
		assertEquals("minecraft:block/oak_log_top", real.faces("minecraft:oak_log[axis=z]")[2].texture());

		// shapes that are not full cubes come as boxes
		TextureLibrary.Model slab = real.model("minecraft:oak_slab[type=bottom,waterlogged=false]");
		assertNull(slab.cube());
		assertEquals(8.0, slab.elements().get(0).to()[1]);
		assertNotNull(real.model("minecraft:oak_slab[type=double,waterlogged=false]").cube(), "a double slab is a cube");
		TextureLibrary.Model path = real.model("minecraft:dirt_path");
		assertNull(path.cube());
		assertEquals(15.0, path.elements().get(0).to()[1]);
		assertEquals("minecraft:block/dirt_path_top", path.elements().get(0).faces().get("up").texture());
		// multipart: post alone, then post plus two arms
		int post = real.model("minecraft:oak_fence[east=false,north=false,south=false,waterlogged=false,west=false]").elements().size();
		int withArms = real.model("minecraft:oak_fence[east=true,north=true,south=false,waterlogged=false,west=false]").elements().size();
		assertTrue(withArms > post, post + " vs " + withArms);
		TextureLibrary.Model repeater = real.model("minecraft:repeater[delay=1,facing=east,locked=false,powered=false]");
		assertTrue(repeater.elements().size() >= 3);
		assertEquals(270, repeater.elements().get(0).y());
		assertTrue(TextureLibrary.toJson(repeater.elements()).size() >= 3);
		assertNotNull(real.model("minecraft:poppy").elements(), "plants are crossed planes");
		TextureLibrary.Model bell = real.model("minecraft:bell[attachment=floor,facing=north,powered=false]");
		assertTrue(bell.elements().stream().anyMatch(e -> e.faces().get("north").texture().equals("minecraft:entity/bell/bell_body")),
				"the bell gets its body");
		assertNotNull(real.png("minecraft:entity/bell/bell_body"));
		// redstone: dark red when off, bright red at full power, never grass green
		TextureLibrary.Model dust = real.model("minecraft:redstone_wire[east=side,north=side,power=0,south=side,west=side]");
		int off = dust.elements().stream().flatMap(e -> e.faces().values().stream()).mapToInt(TextureLibrary.ElementFace::tint)
				.filter(c -> c >= 0).findFirst().orElseThrow();
		assertEquals(0x4D0000, off);
	}
}