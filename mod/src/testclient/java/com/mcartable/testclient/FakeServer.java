package com.mcartable.testclient;

import com.mcartable.net.RegionSource;
import com.mcartable.net.StreamServer;
import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;

import java.net.InetSocketAddress;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.TimeUnit;

/**
 * The real {@link StreamServer} with a made-up world, so viewers can be tested without Minecraft.
 * A small pattern of blocks is generated, and one block toggles every second to exercise block_update.
 * <p>
 * Usage: {@code gradlew fakeServer [--args="port"]} (default 8765). Ctrl+C to stop.
 */
public final class FakeServer {
	private FakeServer() {}

	public static void main(String[] args) throws Exception {
		int port = args.length > 0 ? Integer.parseInt(args[0]) : 8765;
		Region region = new Region(-16, 60, -16, 32, 24, 32);
		Map<Long, String> edits = new ConcurrentHashMap<>();
		ScheduledExecutorService serverThread = Executors.newSingleThreadScheduledExecutor(r -> new Thread(r, "fake-server-thread"));

		RegionSource source = new RegionSource() {
			@Override public String dimension() { return "minecraft:overworld"; }
			@Override public Region region() { return region; }
			@Override public String stateAt(int x, int y, int z) {
				String edited = edits.get(key(x, y, z));
				return edited != null ? edited : generated(x, y, z);
			}
		};

		StreamServer server = new StreamServer(new InetSocketAddress("0.0.0.0", port), serverThread, source, "fake-server", "26.4.1");
		server.startAndWait(5000);
		System.out.println("Fake server on ws://localhost:" + port + ", region " + region + ". Ctrl+C to stop.");

		int[] toggle = {0};
		serverThread.scheduleAtFixedRate(() -> {
			String state = (toggle[0]++ % 2 == 0) ? "minecraft:gold_block" : "minecraft:air";
			edits.put(key(0, 66, 0), state);
			server.broadcastBlockUpdates(List.of(new Protocol.BlockChange(0, 66, 0, state)));
		}, 1, 1, TimeUnit.SECONDS);

		Runtime.getRuntime().addShutdownHook(new Thread(() -> {
			try {
				server.stop(1000);
			} catch (InterruptedException ignored) {
				Thread.currentThread().interrupt();
			}
		}));
		Thread.currentThread().join();
	}

	private static long key(int x, int y, int z) {
		return ((long) x & 0x1FFFFF) << 42 | ((long) y & 0x1FFFFF) << 21 | ((long) z & 0x1FFFFF);
	}

	/** Grass on dirt on stone, a water pool, and a small tree. */
	private static String generated(int x, int y, int z) {
		if (y < 62) return "minecraft:stone";
		if (y < 64) return "minecraft:dirt";
		boolean pool = x >= 4 && x <= 9 && z >= -10 && z <= -4;
		if (y == 64) return pool ? "minecraft:water[level=0]" : "minecraft:grass_block[snowy=false]";
		if (x == -6 && z == 6 && y <= 69) return "minecraft:oak_log[axis=y]";
		if (y >= 68 && y <= 71 && Math.abs(x + 6) <= 2 && Math.abs(z - 6) <= 2) return "minecraft:oak_leaves[distance=1,persistent=false,waterlogged=false]";
		return "minecraft:air";
	}
}
