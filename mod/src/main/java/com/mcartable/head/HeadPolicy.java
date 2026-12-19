package com.mcartable.head;

import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;

/**
 * Decides whether a viewer's pose gets a floating head, and how big. Pure Java, so it can be unit tested.
 *
 * @param maxDistance   how far outside the region (in blocks, on any axis) a head may float
 * @param timeoutMillis poses older than this are treated as gone
 * @param minSize       smallest head, in blocks
 * @param maxSize       largest head, in blocks
 * @param defaultSize   head size when the viewer does not send one
 */
public record HeadPolicy(int maxDistance, long timeoutMillis, double minSize, double maxSize, double defaultSize) {
	public HeadPolicy {
		if (maxDistance < 0 || timeoutMillis <= 0 || minSize <= 0 || maxSize < minSize) {
			throw new IllegalArgumentException("bad head settings");
		}
		defaultSize = clamp(defaultSize, minSize, maxSize);
	}

	/** True if the pose is fresh and close enough to the region to show a head for it. */
	public boolean accepts(Region region, Protocol.Pose pose, long ageMillis) {
		if (ageMillis > timeoutMillis) {
			return false;
		}
		return within(pose.x(), region.originX(), region.originX() + region.sizeX())
				&& within(pose.y(), region.originY(), region.originY() + region.sizeY())
				&& within(pose.z(), region.originZ(), region.originZ() + region.sizeZ());
	}

	/** Head size in blocks for this pose. */
	public double size(Protocol.Pose pose) {
		return pose.headSize() > 0 ? clamp(pose.headSize(), minSize, maxSize) : defaultSize;
	}

	/**
	 * Entity yaw and pitch that make the head's face look along the pose's direction. A fixed display entity
	 * is drawn rotated by {@code rotationYXZ(-yaw, pitch, 0)} (DisplayRenderer), and the player head item's
	 * face points north (-Z) in model space. So the face needs a half turn, and then pitch the other way:
	 * with the face pointing backwards in model space, a positive pitch would tilt it up.
	 *
	 * @return {yaw, pitch} for the entity, in degrees
	 */
	public static float[] displayAngles(float yaw, float pitch, float yawOffset) {
		float y = yaw + 180f + yawOffset;
		y = ((y % 360f) + 540f) % 360f - 180f;
		return new float[] {y, -pitch};
	}

	private boolean within(double v, int min, int maxExclusive) {
		return v >= min - maxDistance && v <= maxExclusive + maxDistance;
	}

	private static double clamp(double v, double min, double max) {
		return Math.max(min, Math.min(max, v));
	}
}
