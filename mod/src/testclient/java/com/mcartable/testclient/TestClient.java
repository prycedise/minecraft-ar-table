package com.mcartable.testclient;

import com.google.gson.JsonObject;
import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.ProtocolException;
import com.mcartable.protocol.SectionSnapshot;
import org.java_websocket.client.WebSocketClient;
import org.java_websocket.framing.CloseFrame;
import org.java_websocket.handshake.ServerHandshake;

import java.net.URI;
import java.util.Comparator;
import java.util.HashMap;
import java.util.Map;
import java.util.concurrent.CountDownLatch;

/**
 * Command-line viewer stand-in. Connects, says hello, decodes the snapshot, prints a summary,
 * then prints block updates as they arrive.
 * <p>
 * Usage: {@code gradlew testClient [--args="ws://host:8765 [--once]"]}
 * {@code --once} exits after the snapshot instead of waiting for updates.
 */
public final class TestClient extends WebSocketClient {
	private final boolean once;
	private final CountDownLatch done = new CountDownLatch(1);
	private volatile int exitCode = 0;

	private Protocol.RegionInfo info;
	private int sectionsReceived;
	private long snapshotStart;
	private final Map<String, Integer> counts = new HashMap<>();

	private TestClient(URI uri, boolean once) {
		super(uri);
		this.once = once;
	}

	public static void main(String[] args) throws Exception {
		String url = "ws://localhost:8765";
		boolean once = false;
		for (String a : args) {
			if (a.equals("--once")) {
				once = true;
			} else {
				url = a;
			}
		}
		TestClient client = new TestClient(new URI(url), once);
		System.out.println("Connecting to " + url + " ...");
		if (!client.connectBlocking()) {
			System.out.println("Could not connect. Is a world open with the mod loaded?");
			System.exit(1);
		}
		client.done.await();
		client.close();
		System.exit(client.exitCode);
	}

	@Override
	public void onOpen(ServerHandshake handshake) {
		System.out.println("Connected. Sending hello.");
		send(Protocol.clientHello("test-client"));
	}

	@Override
	public void onMessage(String text) {
		try {
			handle(Protocol.parse(text));
		} catch (ProtocolException e) {
			System.out.println("Bad message from server: " + e.getMessage());
			exitCode = 2;
			done.countDown();
		}
	}

	private void handle(JsonObject msg) throws ProtocolException {
		switch (Protocol.type(msg)) {
			case Protocol.HELLO -> {
				Protocol.ServerHello h = Protocol.parseServerHello(msg);
				System.out.println("Server: " + h.server() + ", Minecraft " + h.minecraft() + ", protocol " + h.protocol());
			}
			case Protocol.REGION_INFO -> {
				info = Protocol.parseRegionInfo(msg);
				sectionsReceived = 0;
				counts.clear();
				snapshotStart = System.nanoTime();
				System.out.println("Region " + info.region() + " in " + info.dimension() + ", expecting "
						+ info.sectionCount() + " sections");
			}
			case Protocol.SECTION_SNAPSHOT -> {
				SectionSnapshot s = Protocol.parseSectionSnapshot(msg);
				countInsideRegion(s);
				if (++sectionsReceived == info.sectionCount()) {
					printSummary();
					if (once) {
						done.countDown();
					} else {
						System.out.println("Waiting for block updates (Ctrl+C to quit). Break or place blocks inside the region.");
					}
				}
			}
			case Protocol.BLOCK_UPDATE -> {
				for (Protocol.BlockChange b : Protocol.parseBlockUpdate(msg)) {
					System.out.println("  update " + b.x() + " " + b.y() + " " + b.z() + " -> " + b.state());
				}
			}
			case Protocol.ERROR -> System.out.println("Server error: " + Protocol.parseError(msg));
			default -> System.out.println("Unknown message type: " + Protocol.type(msg));
		}
	}

	private void countInsideRegion(SectionSnapshot s) throws ProtocolException {
		int[] indices = s.decodeIndices();
		for (int ly = 0; ly < 16; ly++) {
			for (int lz = 0; lz < 16; lz++) {
				for (int lx = 0; lx < 16; lx++) {
					if (info.region().contains(s.x() * 16 + lx, s.y() * 16 + ly, s.z() * 16 + lz)) {
						counts.merge(s.palette().get(indices[SectionSnapshot.localIndex(lx, ly, lz)]), 1, Integer::sum);
					}
				}
			}
		}
	}

	private void printSummary() {
		long total = counts.values().stream().mapToLong(Integer::longValue).sum();
		long ms = (System.nanoTime() - snapshotStart) / 1_000_000;
		System.out.println("Snapshot complete: " + sectionsReceived + " sections, " + total + " blocks ("
				+ (total == info.region().volume() ? "matches" : "DOES NOT MATCH") + " region volume), "
				+ counts.size() + " distinct states, " + ms + " ms");
		counts.entrySet().stream()
				.sorted(Map.Entry.<String, Integer>comparingByValue(Comparator.reverseOrder()))
				.limit(10)
				.forEach(e -> System.out.printf("  %6d x %s%n", e.getValue(), e.getKey()));
		if (total != info.region().volume()) {
			exitCode = 3;
		}
	}

	@Override
	public void onClose(int code, String reason, boolean remote) {
		// 1000 = normal close, 1001 = going away (the world or server was closed). Both are clean.
		boolean clean = code == CloseFrame.NORMAL || code == CloseFrame.GOING_AWAY;
		System.out.println((clean ? "Server closed the connection" : "Disconnected unexpectedly")
				+ " (" + code + (reason.isEmpty() ? "" : ", " + reason) + ")");
		if (!clean && exitCode == 0 && done.getCount() > 0) {
			exitCode = 1;
		}
		done.countDown();
	}

	@Override
	public void onError(Exception ex) {
		System.out.println("Error: " + ex);
	}
}
