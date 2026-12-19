package com.mcartable.head;

import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;
import org.junit.jupiter.api.Test;

import static org.junit.jupiter.api.Assertions.*;

class HeadPolicyTest {
	private final Region region = new Region(0, 64, 0, 32, 32, 32);
	private final HeadPolicy policy = new HeadPolicy(16, 3000, 1, 24, 8);

	private static Protocol.Pose at(double x, double y, double z, double size) {
		return new Protocol.Pose(x, y, z, 0f, 0f, size);
	}

	@Test
	void acceptsPosesInAndNearTheRegion() {
		assertTrue(policy.accepts(region, at(16, 80, 16, 0), 0));
		assertTrue(policy.accepts(region, at(-16, 64 + 32 + 16, 48, 0), 0)); // exactly at the limit
		assertFalse(policy.accepts(region, at(-16.5, 80, 16, 0), 0));
		assertFalse(policy.accepts(region, at(16, 200, 16, 0), 0));
		assertFalse(policy.accepts(region, at(16, 80, 1000, 0), 0));
	}

	@Test
	void rejectsStalePoses() {
		assertTrue(policy.accepts(region, at(16, 80, 16, 0), 3000));
		assertFalse(policy.accepts(region, at(16, 80, 16, 0), 3001));
	}

	@Test
	void sizeIsClampedOrDefault() {
		assertEquals(8, policy.size(at(0, 0, 0, 0)));
		assertEquals(11.5, policy.size(at(0, 0, 0, 11.5)));
		assertEquals(24, policy.size(at(0, 0, 0, 500)));
		assertEquals(1, policy.size(at(0, 0, 0, 0.01)));
	}

	@Test
	void defaultSizeIsKeptInRange() {
		assertEquals(24, new HeadPolicy(16, 3000, 1, 24, 100).defaultSize());
	}

	/**
	 * Applies the same rotation as DisplayRenderer (rotationYXZ(-yaw, pitch, 0)) to the head model's face
	 * (-Z) and checks it points where Minecraft's look vector for the pose points.
	 */
	@Test
	void faceLooksWhereTheViewerLooks() {
		for (float yaw = -180; yaw < 180; yaw += 30) {
			for (float pitch = -80; pitch <= 80; pitch += 20) {
				float[] angles = HeadPolicy.displayAngles(yaw, pitch, 0);
				org.joml.Vector3f face = new org.joml.Quaternionf()
						.rotationYXZ((float) Math.toRadians(-angles[0]), (float) Math.toRadians(angles[1]), 0)
						.transform(new org.joml.Vector3f(0, 0, -1));
				double y = Math.toRadians(yaw), p = Math.toRadians(pitch);
				org.joml.Vector3f look = new org.joml.Vector3f(
						(float) (-Math.sin(y) * Math.cos(p)), (float) -Math.sin(p), (float) (Math.cos(y) * Math.cos(p)));
				assertTrue(face.distance(look) < 1e-4, "yaw " + yaw + " pitch " + pitch + ": face " + face + " look " + look);
			}
		}
	}

	@Test
	void yawOffsetIsAddedAndWrapped() {
		assertEquals(-170f, HeadPolicy.displayAngles(0, 0, 10)[0], 1e-4);
		assertEquals(-90f, HeadPolicy.displayAngles(90, 0, 0)[0], 1e-4);
	}

	@Test
	void rejectsNonsenseSettings() {
		assertThrows(IllegalArgumentException.class, () -> new HeadPolicy(-1, 3000, 1, 24, 8));
		assertThrows(IllegalArgumentException.class, () -> new HeadPolicy(16, 0, 1, 24, 8));
		assertThrows(IllegalArgumentException.class, () -> new HeadPolicy(16, 3000, 10, 5, 8));
	}
}
