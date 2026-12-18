package com.mcartable.net;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.SectionSnapshot;
import com.mcartable.region.Region;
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
	};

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
