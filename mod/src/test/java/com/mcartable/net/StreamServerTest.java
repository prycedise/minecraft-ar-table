package com.mcartable.net;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.SectionSnapshot;
import com.mcartable.region.Region;
import com.mcartable.region.RegionLimits;
import org.java_websocket.client.WebSocketClient;
import org.java_websocket.handshake.ServerHandshake;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;

import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.URI;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.TimeUnit;

import static org.junit.jupiter.api.Assertions.*;

/** Drives the real WebSocket server over a socket with a fake world. */
class StreamServerTest {
	private final Map<Long, String> world = new HashMap<>();
	private final List<Protocol.Edit> edits = new java.util.concurrent.CopyOnWriteArrayList<>();
	private volatile Region region = new Region(-8, 60, 8, 20, 10, 12);
	private final ExecutorService serverThread = Executors.newSingleThreadExecutor();
	private StreamServer server;
	private int port;

	private final RegionSource source = new RegionSource() {
		@Override public String dimension() { return "minecraft:overworld"; }
		@Override public Region region() { return region; }
		@Override public String stateAt(int x, int y, int z) {
			return world.getOrDefault(key(x, y, z), y < 64 ? "minecraft:stone" : "minecraft:air");
		}
		@Override public String applyEdit(Protocol.Edit edit, Region area) {
			edits.add(edit);
			return edit.y() > 1000 ? "too high" : null;
		}
		@Override public List<Protocol.CatalogTab> catalog() { return catalog; }
		@Override public void watchedRegionsChanged(List<Region> regions) { watched = regions; }
	};
	private volatile List<Region> watched = List.of();
	/** Empty in most tests, so no catalog message follows the snapshot. */
	private volatile List<Protocol.CatalogTab> catalog = List.of();

	private static long key(int x, int y, int z) {
		return ((long) x & 0x1FFFFF) << 42 | ((long) y & 0x1FFFFF) << 21 | ((long) z & 0x1FFFFF);
	}

	@BeforeEach
	void start() throws Exception {
		try (ServerSocket s = new ServerSocket(0)) {
			port = s.getLocalPort();
		}
		server = new StreamServer(new InetSocketAddress("127.0.0.1", port), serverThread, source, "test", "26.4.1");
		server.startAndWait(5000);
	}

	@AfterEach
	void stop() throws Exception {
		server.stop(1000);
		serverThread.shutdownNow();
	}

	static final class Client extends WebSocketClient {
		final LinkedBlockingQueue<String> inbox = new LinkedBlockingQueue<>();

		Client(int port) throws Exception {
			super(new URI("ws://127.0.0.1:" + port));
		}

		@Override public void onOpen(ServerHandshake h) {}
		@Override public void onMessage(String message) { inbox.add(message); }
		@Override public void onClose(int code, String reason, boolean remote) { inbox.add("{\"type\":\"_closed\"}"); }
		@Override public void onError(Exception ex) {}

		JsonObject next() throws Exception {
			String m = inbox.poll(5, TimeUnit.SECONDS);
			assertNotNull(m, "timed out waiting for a message");
			return Protocol.parse(m);
		}
	}

	private Client connect() throws Exception {
		Client c = new Client(port);
		assertTrue(c.connectBlocking(5, TimeUnit.SECONDS));
		return c;
	}

	/** Receives hello, region_info and all snapshots; returns the region info. */
	private Protocol.RegionInfo receiveFullState(Client c, Map<String, Integer> counts) throws Exception {
		Protocol.RegionInfo info = Protocol.parseRegionInfo(c.next());
		for (int i = 0; i < info.sectionCount(); i++) {
			SectionSnapshot s = Protocol.parseSectionSnapshot(c.next());
			int[] idx = s.decodeIndices();
			for (int ly = 0; ly < 16; ly++) for (int lz = 0; lz < 16; lz++) for (int lx = 0; lx < 16; lx++) {
				if (info.region().contains(s.x() * 16 + lx, s.y() * 16 + ly, s.z() * 16 + lz)) {
					counts.merge(s.palette().get(idx[SectionSnapshot.localIndex(lx, ly, lz)]), 1, Integer::sum);
				}
			}
		}
		return info;
	}

	@Test
	void handshakeSnapshotAndUpdates() throws Exception {
		world.put(key(0, 64, 10), "minecraft:oak_log[axis=y]");
		Client c = connect();
		c.send(Protocol.clientHello("junit"));

		Protocol.ServerHello hello = Protocol.parseServerHello(c.next());
		assertEquals(Protocol.VERSION, hello.protocol());
		assertEquals("26.4.1", hello.minecraft());

		Map<String, Integer> counts = new HashMap<>();
		Protocol.RegionInfo info = receiveFullState(c, counts);
		assertEquals(region, info.region());
		assertEquals(region.sections().size(), info.sectionCount());
		// y 60..63 is stone: 4 layers of 20x12
		assertEquals(4 * 20 * 12, counts.get("minecraft:stone"));
		assertEquals(1, counts.get("minecraft:oak_log[axis=y]"));
		assertEquals(region.volume(), counts.values().stream().mapToInt(Integer::intValue).sum());

		// block updates reach the viewer once the snapshot is sent
		List<Protocol.BlockChange> changes = List.of(new Protocol.BlockChange(1, 65, 9, "minecraft:glass"));
		serverThread.submit(() -> server.broadcastBlockUpdates(changes)).get();
		assertEquals(changes, Protocol.parseBlockUpdate(c.next()));
		c.closeBlocking();
	}

	@Test
	void resendAfterRegionMove() throws Exception {
		Client c = connect();
		c.send(Protocol.clientHello("junit"));
		c.next();
		receiveFullState(c, new HashMap<>());

		region = region.withOrigin(100, 0, 100);
		serverThread.submit(server::resendFullState).get();
		Protocol.RegionInfo info = receiveFullState(c, new HashMap<>());
		assertEquals(100, info.region().originX());
		c.closeBlocking();
	}

	@Test
	void entitiesOnlyWhenChangedAndToLateViewers() throws Exception {
		Client a = connect();
		a.send(Protocol.clientHello("a"));
		a.next();
		receiveFullState(a, new HashMap<>());

		List<Protocol.PlayerInfo> steve = List.of(new Protocol.PlayerInfo("id-1", "Steve", 1.5, 64, 10.25, 90, 80, 10, false));
		serverThread.submit(() -> server.broadcastEntities(steve, 2)).get();
		assertEquals("Steve", Protocol.parseEntities(a.next()).get(0).name());
		// the same list again is not resent: the next message a sees is the block update
		serverThread.submit(() -> server.broadcastEntities(steve, 2)).get();
		serverThread.submit(() -> server.broadcastBlockUpdates(List.of(new Protocol.BlockChange(0, 61, 9, "minecraft:dirt")))).get();
		assertEquals(Protocol.BLOCK_UPDATE, Protocol.type(a.next()));

		// a viewer joining later gets the current players with the next update, even though they did not change
		Client b = connect();
		b.send(Protocol.clientHello("b"));
		b.next();
		receiveFullState(b, new HashMap<>());
		serverThread.submit(() -> server.broadcastEntities(steve, 2)).get();
		assertEquals(steve.get(0).id(), Protocol.parseEntities(b.next()).get(0).id());

		// an empty list is sent once when everyone leaves
		serverThread.submit(() -> server.broadcastEntities(List.of(), 2)).get();
		assertTrue(Protocol.parseEntities(a.next()).isEmpty());
		assertTrue(Protocol.parseEntities(b.next()).isEmpty());
		a.closeBlocking();
		b.closeBlocking();
	}

	@Test
	void catalogOncePerConnectionAndTextureRequestsChecked() throws Exception {
		catalog = List.of(new Protocol.CatalogTab("Building Blocks",
				List.of(new Protocol.CatalogEntry("minecraft:stone", "Stone"))));
		Client c = connect();
		c.send(Protocol.clientHello("junit"));
		c.next();
		receiveFullState(c, new HashMap<>());
		List<Protocol.CatalogTab> tabs = Protocol.parseBlockCatalog(c.next());
		assertEquals("Stone", tabs.get(0).blocks().get(0).name());

		// a resnapshot does not send the catalog again
		serverThread.submit(server::resendFullState).get();
		receiveFullState(c, new HashMap<>());
		serverThread.submit(() -> server.broadcastBlockUpdates(List.of(new Protocol.BlockChange(0, 61, 9, "minecraft:dirt")))).get();
		assertEquals(Protocol.BLOCK_UPDATE, Protocol.type(c.next()));

		// too many states is refused; without a texture library a good request is just ignored
		c.send(Protocol.texturesRequest(java.util.Collections.nCopies(Protocol.MAX_TEXTURE_REQUEST + 1, "minecraft:stone")));
		assertTrue(Protocol.parseError(c.next()).contains("at most"));
		c.closeBlocking();
	}

	@Test
	void rejectsWrongProtocolVersion() throws Exception {
		Client c = connect();
		c.send("{\"type\":\"hello\",\"protocol\":99,\"client\":\"old\"}");
		assertTrue(Protocol.parseError(c.next()).contains("99"));
		assertEquals("_closed", Protocol.type(c.next()));
	}

	@Test
	void rejectsMessagesBeforeHello() throws Exception {
		Client c = connect();
		c.send("{\"type\":\"pose\"}");
		assertEquals(Protocol.ERROR, Protocol.type(c.next()));
		assertEquals("_closed", Protocol.type(c.next()));
	}

	@Test
	void keepsLatestPosePerViewer() throws Exception {
		Client a = connect();
		a.send(Protocol.clientHello("viewer-a"));
		a.next();
		Client b = connect();
		b.send(Protocol.clientHello("viewer-b"));
		b.next();
		assertTrue(server.viewerPoses().isEmpty());

		a.send(Protocol.pose(new Protocol.Pose(1, 70, 2, 10f, 5f, 0)));
		a.send(Protocol.pose(new Protocol.Pose(3, 71, 4, 20f, 6f, 8)));
		b.send(Protocol.pose(new Protocol.Pose(-5, 65, 0, -90f, 0f, 0)));
		List<StreamServer.ViewerPose> poses = waitForPoses(2, p -> p.client().equals("viewer-a") && p.pose().x() == 3);

		StreamServer.ViewerPose pa = poses.stream().filter(p -> p.client().equals("viewer-a")).findFirst().orElseThrow();
		StreamServer.ViewerPose pb = poses.stream().filter(p -> p.client().equals("viewer-b")).findFirst().orElseThrow();
		assertEquals(new Protocol.Pose(3, 71, 4, 20f, 6f, 8), pa.pose());
		assertEquals(-90f, pb.pose().yaw());
		assertNotEquals(pa.id(), pb.id());
		assertTrue(pa.ageMillis() < 5000);

		// a viewer that leaves takes its pose with it
		a.closeBlocking();
		waitForPoses(1, p -> p.client().equals("viewer-b"));
		b.closeBlocking();
	}

	@Test
	void badPoseGetsErrorAndKeepsConnection() throws Exception {
		Client c = connect();
		c.send(Protocol.clientHello("junit"));
		c.next();
		receiveFullState(c, new HashMap<>());
		c.send("{\"type\":\"pose\",\"position\":{\"x\":0,\"y\":0},\"yaw\":0,\"pitch\":0}");
		assertTrue(Protocol.parseError(c.next()).startsWith("bad pose"));
		assertTrue(c.isOpen());
		assertTrue(server.viewerPoses().isEmpty());
		c.closeBlocking();
	}

	@Test
	void eachViewerMovesItsOwnArea() throws Exception {
		server.setViewerToken("pw");
		server.setRegionLimits(new RegionLimits(64, 64, -64, 320));
		Client a = connect();
		a.send(Protocol.clientHello("a", "pw"));
		a.next();
		Protocol.RegionInfo first = receiveFullState(a, new HashMap<>());
		assertEquals(new Protocol.Area(false, 64, 64), first.area());
		Client b = connect(); // watch only: no area controls
		b.send(Protocol.clientHello("b"));
		b.next();
		assertNull(receiveFullState(b, new HashMap<>()).area());

		// a moves and grows its own area; it is slid down to stay under the build limit
		a.send(Protocol.regionRequest(new Region(200, 310, -40, 48, 16, 40)));
		Protocol.RegionInfo moved = receiveFullState(a, new HashMap<>());
		assertEquals(new Region(200, 304, -40, 48, 16, 40), moved.region());
		assertTrue(moved.area().own());
		waitFor(() -> watched.size() == 2, "both areas watched");

		// block changes go only to the viewer whose area holds them
		serverThread.submit(() -> server.broadcastBlockUpdates(List.of(
				new Protocol.BlockChange(210, 305, -30, "minecraft:glass"),
				new Protocol.BlockChange(0, 61, 9, "minecraft:dirt")))).get();
		assertEquals(210, Protocol.parseBlockUpdate(a.next()).get(0).x());
		List<Protocol.BlockChange> forB = Protocol.parseBlockUpdate(b.next());
		assertEquals(1, forB.size());
		assertEquals(0, forB.get(0).x());

		// too big, and not allowed without the password
		a.send(Protocol.regionRequest(new Region(0, 0, 0, 65, 16, 16)));
		assertTrue(Protocol.parseError(a.next()).contains("64 blocks wide"));
		b.send(Protocol.regionRequest(new Region(0, 0, 0, 16, 16, 16)));
		assertTrue(Protocol.parseError(b.next()).contains("password"));

		// back to the default area, then the old area is no longer watched
		a.send(Protocol.regionRequest(null));
		assertEquals(region, receiveFullState(a, new HashMap<>()).region());
		waitFor(() -> watched.equals(List.of(region)), "only the default area watched");
		a.closeBlocking();
		b.closeBlocking();
		waitFor(() -> watched.isEmpty(), "nothing watched once everyone left");
	}

	@Test
	void keepingMoveSendsOnlyChangedSections() throws Exception {
		server.setViewerToken("pw");
		server.setRegionLimits(new RegionLimits(16, 16, -64, 320, RegionLimits.VIEWER_BUFFER));
		Region aligned = new Region(0, 48, 0, 32, 32, 32); // 2x2x2 sections, bigger than 16 thanks to the buffer
		Client c = connect();
		c.send(Protocol.clientHello("c", "pw", aligned));
		c.next();
		assertEquals(aligned, receiveFullState(c, new HashMap<>()).region());

		// one section east: only the new column of 2x2 sections comes
		Region moved = aligned.withOrigin(16, 48, 0);
		c.send(Protocol.regionRequest(moved, true));
		Protocol.RegionInfo info = Protocol.parseRegionInfo(c.next());
		assertTrue(info.keep());
		assertEquals(moved, info.region());
		assertEquals(4, info.sectionCount());
		for (int i = 0; i < 4; i++) {
			assertEquals(2, Protocol.parseSectionSnapshot(c.next()).x());
		}
		// beyond the buffer is refused
		c.send(Protocol.regionRequest(new Region(0, 0, 0, 16 + RegionLimits.VIEWER_BUFFER + 1, 16, 16), true));
		assertTrue(Protocol.parseError(c.next()).contains("16 blocks wide"));
		c.closeBlocking();
	}

	@Test
	void helloCanAskForTheLastArea() throws Exception {
		server.setViewerToken("pw");
		server.setRegionLimits(new RegionLimits(64, 64, -64, 320));
		Region last = new Region(500, 70, 500, 32, 32, 32);
		Client c = connect();
		c.send(Protocol.clientHello("c", "pw", last));
		c.next();
		assertEquals(last, receiveFullState(c, new HashMap<>()).region());
		c.closeBlocking();

		// one that is no longer allowed falls back to the default area
		server.setRegionLimits(new RegionLimits(16, 64, -64, 320));
		Client d = connect();
		d.send(Protocol.clientHello("d", "pw", last));
		d.next();
		assertEquals(region, receiveFullState(d, new HashMap<>()).region());
		d.closeBlocking();
	}

	@Test
	void chunkResendAndPlayersPerArea() throws Exception {
		Client c = connect();
		c.send(Protocol.clientHello("c"));
		c.next();
		receiveFullState(c, new HashMap<>());
		// region x -8..11, z 8..19: chunk (0, 0) holds sections x 0, z 0 at y 3 (48..63) and y 4 (64..79)
		serverThread.submit(() -> server.resendChunk(0, 0)).get();
		assertEquals(0, Protocol.parseSectionSnapshot(c.next()).x());
		assertEquals(0, Protocol.parseSectionSnapshot(c.next()).z());
		serverThread.submit(() -> server.resendChunk(5, 5)).get(); // not in the area: nothing

		List<Protocol.PlayerInfo> players = List.of(
				new Protocol.PlayerInfo("near", "Alex", 13, 64, 10, 0, 0, 0, false),
				new Protocol.PlayerInfo("far", "Steve", 40, 64, 10, 0, 0, 0, false));
		serverThread.submit(() -> server.broadcastEntities(players, 2)).get();
		List<Protocol.PlayerInfo> seen = Protocol.parseEntities(c.next());
		assertEquals(List.of("near"), seen.stream().map(Protocol.PlayerInfo::id).toList());

		// following a player: they come wherever they are
		c.send(Protocol.follow("far"));
		Thread.sleep(200); // the message is handled on the socket thread
		serverThread.submit(() -> server.broadcastEntities(players, 2)).get();
		seen = Protocol.parseEntities(c.next());
		assertEquals(List.of("near", "far"), seen.stream().map(Protocol.PlayerInfo::id).toList());
		assertNull(Protocol.parseFollow(Protocol.parse(Protocol.follow(null))));
		c.closeBlocking();
	}

	private static void waitFor(java.util.function.BooleanSupplier condition, String what) throws InterruptedException {
		long deadline = System.currentTimeMillis() + 5000;
		while (!condition.getAsBoolean()) {
			if (System.currentTimeMillis() > deadline) {
				fail("timed out: " + what);
			}
			Thread.sleep(10);
		}
	}

	/** Polls until there are {@code count} poses and one matches {@code condition}. */
	private List<StreamServer.ViewerPose> waitForPoses(int count, java.util.function.Predicate<StreamServer.ViewerPose> condition)
			throws InterruptedException {
		long deadline = System.currentTimeMillis() + 5000;
		while (System.currentTimeMillis() < deadline) {
			List<StreamServer.ViewerPose> poses = server.viewerPoses();
			if (poses.size() == count && poses.stream().anyMatch(condition)) {
				return poses;
			}
			Thread.sleep(10);
		}
		fail("poses never arrived: " + server.viewerPoses());
		return List.of();
	}

	@Test
	void editsNeedThePassword() throws Exception {
		Protocol.Edit place = new Protocol.Edit(Protocol.PLACE, 0, 65, 10, "minecraft:stone");

		// no password configured: editing is off for everyone
		Client off = connect();
		off.send(Protocol.clientHello("junit", "anything"));
		off.next();
		receiveFullState(off, new HashMap<>());
		off.send(Protocol.edit(place));
		assertTrue(Protocol.parseError(off.next()).contains("editing is off"));
		off.closeBlocking();

		server.setViewerToken("letmein");
		Client wrong = connect();
		wrong.send(Protocol.clientHello("junit", "nope"));
		wrong.next();
		receiveFullState(wrong, new HashMap<>());
		wrong.send(Protocol.edit(place));
		assertTrue(Protocol.parseError(wrong.next()).contains("password"));
		wrong.closeBlocking();
		assertTrue(edits.isEmpty());

		Client right = connect();
		right.send(Protocol.clientHello("junit", "letmein"));
		right.next();
		receiveFullState(right, new HashMap<>());
		right.send(Protocol.edit(place));
		right.send(Protocol.edit(new Protocol.Edit(Protocol.BREAK, 0, 2000, 10, null)));
		assertTrue(Protocol.parseError(right.next()).contains("too high")); // refusals come back
		assertEquals(List.of(place, new Protocol.Edit(Protocol.BREAK, 0, 2000, 10, null)), edits);
		right.closeBlocking();
	}

	@Test
	void reportsBadJsonWithoutDisconnecting() throws Exception {
		Client c = connect();
		c.send(Protocol.clientHello("junit"));
		c.next();
		receiveFullState(c, new HashMap<>());
		c.send("this is not json");
		assertEquals(Protocol.ERROR, Protocol.type(c.next()));
		assertTrue(c.isOpen());
		c.closeBlocking();
	}
}
