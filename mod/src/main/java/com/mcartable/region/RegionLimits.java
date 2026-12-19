package com.mcartable.region;

/**
 * What areas a viewer may ask for: at most {@code maxWidth} blocks along x and z and {@code maxHeight}
 * along y that it shows, plus {@code buffer} blocks it may load around them (so it can pan without waiting),
 * inside the world's build height ({@code minY} inclusive to {@code maxYExclusive}).
 */
public record RegionLimits(int maxWidth, int maxHeight, int minY, int maxYExclusive, int buffer) {
	/** Far enough for any real world; keeps arithmetic on block coordinates safe. */
	public static final int MAX_COORDINATE = 30_000_000;
	/**
	 * What viewers load around what they show: a section on each side, plus up to two sections' worth lost
	 * to lining the loaded area up with sections (a 34-wide view can touch 4 sections, then 6 are loaded).
	 */
	public static final int VIEWER_BUFFER = 64;

	public RegionLimits {
		if (maxWidth < 1 || maxHeight < 1 || maxYExclusive <= minY || buffer < 0) {
			throw new IllegalArgumentException("bad region limits");
		}
	}

	public RegionLimits(int maxWidth, int maxHeight, int minY, int maxYExclusive) {
		this(maxWidth, maxHeight, minY, maxYExclusive, 0);
	}

	/** The outcome of checking a request: the region to use (moved to fit the world's height), or why not. */
	public record Checked(Region region, String problem) {}

	public Checked check(Region r) {
		if (r.sizeX() > maxWidth + buffer || r.sizeZ() > maxWidth + buffer) {
			return new Checked(null, "the area can be at most " + maxWidth + " blocks wide (maxRegionWidth)");
		}
		int worldHeight = maxYExclusive - minY;
		if (r.sizeY() > Math.min(maxHeight + buffer, worldHeight)) {
			return new Checked(null, "the area can be at most " + Math.min(maxHeight, worldHeight) + " blocks tall (maxRegionHeight)");
		}
		if (Math.abs((long) r.originX()) > MAX_COORDINATE || Math.abs((long) r.originZ()) > MAX_COORDINATE) {
			return new Checked(null, "that is outside the world");
		}
		// slide it up or down so it stays inside the build height
		int y = Math.max(minY, Math.min(r.originY(), maxYExclusive - r.sizeY()));
		return new Checked(r.withOrigin(r.originX(), y, r.originZ()), null);
	}
}
