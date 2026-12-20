package com.mcartable.protocol;

import com.google.gson.JsonObject;
import com.mcartable.region.Region;
import org.junit.jupiter.api.Test;

import java.util.List;

import static org.junit.jupiter.api.Assertions.*;

class ProtocolTest {
	@Test
	void helloRoundTrip() throws Exception {
		Protocol.ClientHello c = Protocol.parseClientHello(Protocol.parse(Protocol.clientHello("phone")));
		assertEquals(new Protocol.ClientHello(0, "phone", ""), c);
		assertEquals("secret", Protocol.parseClientHello(Protocol.parse(Protocol.clientHello("quest", "secret"))).token());

		Protocol.ServerHello s = Protocol.parseServerHello(Protocol.parse(Protocol.serverHello("artable 0.1", "26.4.1")));
		assertEquals(new Protocol.ServerHello(0, "artable 0.1", "26.4.1"), s);
	}

	@Test
	void regionInfoRoundTrip() throws Exception {
		Protocol.RegionInfo info = new Protocol.RegionInfo("minecraft:overworld", new Region(-4, 81, -8, 32, 32, 32), "26.4.1", 27);
		assertEquals(info, Protocol.parseRegionInfo(Protocol.parse(Protocol.regionInfo(info))));
	}

	@Test
	void blockUpdateRoundTrip() throws Exception {
		List<Protocol.BlockChange> blocks = List.of(
				new Protocol.BlockChange(1, 2, 3, "minecraft:stone"),
				new Protocol.BlockChange(-1, 64, 0, "minecraft:oak_stairs[facing=north,half=bottom,shape=straight,waterlogged=false]"));
		assertEquals(blocks, Protocol.parseBlockUpdate(Protocol.parse(Protocol.blockUpdate(blocks))));
	}

	@Test
	void errorRoundTrip() throws Exception {
		assertEquals("nope", Protocol.parseError(Protocol.parse(Protocol.error("nope"))));
	}

	@Test
	void sectionSnapshotRoundTrip() throws Exception {
		Region region = new Region(0, 0, 0, 16, 16, 16);
		SectionSnapshot s = SectionSnapshot.encode(region, new Region.SectionPos(0, 0, 0),
				(x, y, z) -> y < 4 ? "minecraft:stone" : (x == 3 && z == 5 ? "minecraft:oak_log[axis=y]" : "minecraft:air"));
		SectionSnapshot back = Protocol.parseSectionSnapshot(Protocol.parse(Protocol.sectionSnapshot(s)));
		assertEquals(s.palette(), back.palette());
		assertArrayEquals(s.runs(), back.runs());
		assertArrayEquals(s.decodeIndices(), back.decodeIndices());
	}

	@Test
	void poseRoundTrip() throws Exception {
		Protocol.Pose pose = new Protocol.Pose(10.25, 70.5, -3.125, 45f, -30f, 11.5);
		assertEquals(pose, Protocol.parsePose(Protocol.parse(Protocol.pose(pose))));
		Protocol.Pose noSize = new Protocol.Pose(0, 64, 0, 0f, 0f, 0);
		assertEquals(noSize, Protocol.parsePose(Protocol.parse(Protocol.pose(noSize))));
	}

	@Test
	void poseWrapsYawAndClampsPitch() throws Exception {
		Protocol.Pose p = Protocol.parsePose(Protocol.parse(
				"{\"type\":\"pose\",\"position\":{\"x\":0,\"y\":0,\"z\":0},\"yaw\":270,\"pitch\":120}"));
		assertEquals(-90f, p.yaw());
		assertEquals(90f, p.pitch());
		assertEquals(0, p.headSize());
	}

	@Test
	void rejectsBadPoses() {
		assertThrows(ProtocolException.class, () -> Protocol.parsePose(Protocol.parse(
				"{\"type\":\"pose\",\"yaw\":0,\"pitch\":0}")));
		assertThrows(ProtocolException.class, () -> Protocol.parsePose(Protocol.parse(
				"{\"type\":\"pose\",\"position\":{\"x\":0,\"y\":\"1\",\"z\":0},\"yaw\":0,\"pitch\":0}")));
		assertThrows(ProtocolException.class, () -> Protocol.parsePose(Protocol.parse(
				"{\"type\":\"pose\",\"position\":{\"x\":0,\"y\":1e999,\"z\":0},\"yaw\":0,\"pitch\":0}")));
		assertThrows(ProtocolException.class, () -> Protocol.parsePose(Protocol.parse(
				"{\"type\":\"pose\",\"position\":{\"x\":0,\"y\":0,\"z\":0},\"yaw\":0,\"pitch\":0,\"headSize\":-1}")));
	}

	@Test
	void editRoundTrip() throws Exception {
		Protocol.Edit place = new Protocol.Edit(Protocol.PLACE, 1, 65, -2, "minecraft:stone");
		assertEquals(place, Protocol.parseEdit(Protocol.parse(Protocol.edit(place))));
		Protocol.Edit brk = new Protocol.Edit(Protocol.BREAK, 1, 65, -2, null);
		assertEquals(brk, Protocol.parseEdit(Protocol.parse(Protocol.edit(brk))));
		// break ignores a state if one is sent
		assertNull(Protocol.parseEdit(Protocol.parse("{\"type\":\"edit\",\"action\":\"break\",\"x\":0,\"y\":0,\"z\":0,\"state\":\"minecraft:tnt\"}")).state());
	}

	@Test
	void rejectsBadEdits() {
		assertThrows(ProtocolException.class, () -> Protocol.parseEdit(Protocol.parse("{\"type\":\"edit\",\"action\":\"explode\",\"x\":0,\"y\":0,\"z\":0}")));
		assertThrows(ProtocolException.class, () -> Protocol.parseEdit(Protocol.parse("{\"type\":\"edit\",\"action\":\"place\",\"x\":0,\"y\":0,\"z\":0}")));
		assertThrows(ProtocolException.class, () -> Protocol.parseEdit(Protocol.parse("{\"type\":\"edit\",\"action\":\"break\",\"x\":0.5,\"y\":0,\"z\":0}")));
	}

	@Test
	void entitiesRoundTripRounded() throws Exception {
		Protocol.PlayerInfo p = new Protocol.PlayerInfo("069a79f4-44e9-4726-a5be-fca90e38aaf5", "Notch",
				10.123456, 64.0, -3.999, -45.04f, 30.06f, 12.5f, true);
		String text = Protocol.entities(List.of(p, new Protocol.PlayerInfo("b", "Alex", 0, 0, 0, 0, 0, 0, false)));
		List<Protocol.PlayerInfo> back = Protocol.parseEntities(Protocol.parse(text));
		assertEquals(2, back.size());
		Protocol.PlayerInfo q = back.get(0);
		assertEquals(p.id(), q.id());
		assertEquals("Notch", q.name());
		assertEquals(10.12, q.x(), 1e-9);
		assertEquals(-4.0, q.z(), 1e-9);
		assertEquals(-45.0f, q.yaw(), 1e-4);
		assertEquals(30.1f, q.headYaw(), 1e-4);
		assertTrue(q.sneaking());
		assertFalse(back.get(1).sneaking());
		assertFalse(text.contains("-0.0"), text);
		// the same player standing still gives the same text, so the server can skip it
		assertEquals(text, Protocol.entities(List.of(
				new Protocol.PlayerInfo(p.id(), "Notch", 10.1249, 64.0, -3.9951, -45.01f, 30.08f, 12.52f, true),
				new Protocol.PlayerInfo("b", "Alex", 0.001, 0, -0.001, 0, 0, 0, false))));
		assertTrue(Protocol.parseEntities(Protocol.parse(Protocol.entities(List.of()))).isEmpty());
		assertThrows(ProtocolException.class, () -> Protocol.parseEntities(Protocol.parse("{\"type\":\"entities\",\"players\":[{\"id\":\"a\"}]}")));
	}

	@Test
	void mobsAndModelsRoundTrip() throws Exception {
		Protocol.MobInfo cow = new Protocol.MobInfo("c1", "minecraft:cow", 1.234, 64, -3.5, 90.04f, 120f, -10f,
				0.9f, 1.4f, "1|minecraft:textures/entity/cow/temperate_cow.png", 0.5f, null, null);
		Protocol.MobInfo drop = new Protocol.MobInfo("i1", "minecraft:item", 0, 0, 0, 0, 0, 0, 0.25f, 0.25f,
				null, 1f, null, "minecraft:item/diamond");
		JsonObject o = Protocol.parse(Protocol.entities(List.of(), List.of(cow, drop)));
		List<Protocol.MobInfo> mobs = Protocol.parseMobs(o);
		assertEquals(2, mobs.size());
		assertEquals(1.23, mobs.get(0).x(), 1e-9);
		assertEquals(90f, mobs.get(0).yaw(), 1e-4);
		assertEquals(cow.look(), mobs.get(0).look());
		assertEquals(0.5f, mobs.get(0).scale(), 1e-6);
		assertNull(mobs.get(0).item());
		assertEquals("minecraft:item/diamond", mobs.get(1).item());
		assertEquals(1f, mobs.get(1).scale());
		assertTrue(Protocol.parseEntities(o).isEmpty());
		assertFalse(Protocol.parse(Protocol.entities(List.of())).has("mobs"), "no mobs, no field");

		JsonObject model = new JsonObject();
		model.addProperty("texture", "t");
		JsonObject m = Protocol.parse(Protocol.entityModels(java.util.Map.of("k", model), java.util.Map.of("t#0,0,1,1", new byte[] {1, 2})));
		assertEquals(Protocol.ENTITY_MODELS, m.get("type").getAsString());
		assertEquals("AQI=", m.getAsJsonObject("textures").get("t#0,0,1,1").getAsString());
		assertEquals("t", m.getAsJsonObject("models").getAsJsonObject("k").get("texture").getAsString());
	}

	@Test
	void playerSkinLookRoundTrip() throws Exception {
		Protocol.PlayerInfo p = new Protocol.PlayerInfo("a", "Alex", 1, 2, 3, 0, 0, 0, false, "player/0123/slim/64");
		String text = Protocol.entities(List.of(p, p.withLook(null)));
		List<Protocol.PlayerInfo> back = Protocol.parseEntities(Protocol.parse(text));
		assertEquals("player/0123/slim/64", back.get(0).look());
		assertNull(back.get(1).look());
		assertFalse(text.contains("\"look\":null"));
	}

	@Test
	void playerListRoundTrip() throws Exception {
		List<Protocol.ListedPlayer> list = Protocol.parsePlayerList(Protocol.parse(Protocol.playerList(List.of(
				new Protocol.ListedPlayer("a", "Alex", "minecraft:the_nether", 10.6, 64.2, -3.4)))));
		assertEquals(1, list.size());
		assertEquals("Alex", list.get(0).name());
		assertEquals("minecraft:the_nether", list.get(0).dimension());
		assertEquals(11, list.get(0).x(), 1e-9, "whole blocks");
		assertEquals(-3, list.get(0).z(), 1e-9);
	}

	@Test
	void areaMessagesRoundTrip() throws Exception {
		Region area = new Region(-40, 60, 100, 48, 32, 64);
		assertEquals(area, Protocol.parseRegionRequest(Protocol.parse(Protocol.regionRequest(area))));
		assertNull(Protocol.parseRegionRequest(Protocol.parse(Protocol.regionRequest(null))));
		assertThrows(ProtocolException.class, () -> Protocol.parseRegionRequest(Protocol.parse(
				"{\"type\":\"region_request\",\"origin\":{\"x\":0,\"y\":0,\"z\":0},\"size\":{\"x\":0,\"y\":16,\"z\":16}}")));

		assertEquals(area, Protocol.parseClientHello(Protocol.parse(Protocol.clientHello("q", "pw", area))).region());
		assertNull(Protocol.parseClientHello(Protocol.parse(Protocol.clientHello("q", "pw"))).region());

		Protocol.RegionInfo info = new Protocol.RegionInfo("minecraft:overworld", area, "26.4.1", 48, new Protocol.Area(true, 64, 48));
		assertEquals(info, Protocol.parseRegionInfo(Protocol.parse(Protocol.regionInfo(info))));
		Protocol.RegionInfo kept = new Protocol.RegionInfo("minecraft:overworld", area, "26.4.1", 3, null, true);
		assertEquals(kept, Protocol.parseRegionInfo(Protocol.parse(Protocol.regionInfo(kept))));
		assertTrue(Protocol.regionRequestKeeps(Protocol.parse(Protocol.regionRequest(area, true))));
		assertFalse(Protocol.regionRequestKeeps(Protocol.parse(Protocol.regionRequest(area))));
	}

	@Test
	void placementRoundTripAndChecks() throws Exception {
		Protocol.Edit e = new Protocol.Edit(Protocol.PLACE, 4, 65, -2, "minecraft:oak_stairs",
				new Protocol.Placement("north", 4.25, 65.75, -1.0, 170f, 35f));
		assertEquals(e, Protocol.parseEdit(Protocol.parse(Protocol.edit(e))));

		// without a hit point, and with angles to wrap and clamp
		Protocol.Edit bare = Protocol.parseEdit(Protocol.parse(
				"{\"type\":\"edit\",\"action\":\"place\",\"x\":0,\"y\":0,\"z\":0,\"state\":\"minecraft:stone\",\"face\":\"up\",\"yaw\":370,\"pitch\":-120}"));
		assertFalse(bare.placement().hasHit());
		assertEquals(10f, bare.placement().yaw(), 1e-4);
		assertEquals(-90f, bare.placement().pitch(), 1e-4);

		// older viewers send no face: no placement, the state is placed as given
		assertNull(Protocol.parseEdit(Protocol.parse(
				"{\"type\":\"edit\",\"action\":\"place\",\"x\":0,\"y\":0,\"z\":0,\"state\":\"minecraft:stone\"}")).placement());
		assertThrows(ProtocolException.class, () -> Protocol.parseEdit(Protocol.parse(
				"{\"type\":\"edit\",\"action\":\"place\",\"x\":0,\"y\":0,\"z\":0,\"state\":\"minecraft:stone\",\"face\":\"sideways\"}")));
	}

	@Test
	void catalogAndTextureRequestRoundTrip() throws Exception {
		List<Protocol.CatalogTab> tabs = List.of(
				new Protocol.CatalogTab("Building Blocks", List.of(
						new Protocol.CatalogEntry("minecraft:stone", "Stone"),
						new Protocol.CatalogEntry("minecraft:oak_stairs[facing=north,half=bottom,shape=straight,waterlogged=false]", "Oak Stairs"))),
				new Protocol.CatalogTab("Redstone Blocks", List.of(new Protocol.CatalogEntry("minecraft:lever[face=wall,facing=north,powered=false]", "Lever"))));
		assertEquals(tabs, Protocol.parseBlockCatalog(Protocol.parse(Protocol.blockCatalog(tabs))));
		assertThrows(ProtocolException.class, () -> Protocol.parseBlockCatalog(Protocol.parse(
				"{\"type\":\"block_catalog\",\"tabs\":[{\"name\":\"x\",\"blocks\":[[\"minecraft:stone\"]]}]}")));

		List<String> states = List.of("minecraft:stone", "minecraft:glass");
		assertEquals(states, Protocol.parseTexturesRequest(Protocol.parse(Protocol.texturesRequest(states))));
	}

	@Test
	void rejectsBadMessages() {
		assertThrows(ProtocolException.class, () -> Protocol.parse("not json {"));
		assertThrows(ProtocolException.class, () -> Protocol.parse("[1,2]"));
		assertThrows(ProtocolException.class, () -> Protocol.parse("{\"x\":1}"));
		assertThrows(ProtocolException.class, () -> Protocol.parseClientHello(Protocol.parse("{\"type\":\"hello\",\"protocol\":\"0\"}")));
		assertThrows(ProtocolException.class, () -> Protocol.parseClientHello(Protocol.parse("{\"type\":\"hello\",\"protocol\":0.5}")));
		assertThrows(ProtocolException.class, () -> Protocol.parseBlockUpdate(Protocol.parse("{\"type\":\"hello\"}")));
	}

	@Test
	void rejectsSnapshotWithWrongBlockCount() throws Exception {
		JsonObject bad = Protocol.parse("{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":0,\"z\":0},"
				+ "\"palette\":[\"minecraft:air\"],\"indices\":[4095,0]}");
		assertThrows(ProtocolException.class, () -> Protocol.parseSectionSnapshot(bad));
		JsonObject badIndex = Protocol.parse("{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":0,\"z\":0},"
				+ "\"palette\":[\"minecraft:air\"],\"indices\":[4096,1]}");
		assertThrows(ProtocolException.class, () -> Protocol.parseSectionSnapshot(badIndex));
	}
}
