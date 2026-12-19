package com.mcartable.region;

import java.util.ArrayList;
import java.util.List;

/**
 * An axis-aligned cuboid of blocks: {@code origin} is the minimum corner (inclusive),
 * {@code size} is the extent along each axis. Pure Java so it can be unit tested
 * without Minecraft on the classpath.
 */
public record Region(int originX, int originY, int originZ, int sizeX, int sizeY, int sizeZ) {
	public static final int SECTION_SIZE = 16;

	public Region {
		if (sizeX <= 0 || sizeY <= 0 || sizeZ <= 0) {
			throw new IllegalArgumentException("Region size must be positive, got " + sizeX + "x" + sizeY + "x" + sizeZ);
		}
	}

	public int maxX() { return originX + sizeX - 1; }
	public int maxY() { return originY + sizeY - 1; }
	public int maxZ() { return originZ + sizeZ - 1; }

	public long volume() {
		return (long) sizeX * sizeY * sizeZ;
	}

	public boolean contains(int x, int y, int z) {
		return x >= originX && x <= maxX()
				&& y >= originY && y <= maxY()
				&& z >= originZ && z <= maxZ();
	}

	/** True if the point (decimal world coordinates) is inside the region grown by {@code margin} blocks on every side. */
	public boolean near(double x, double y, double z, double margin) {
		return x >= originX - margin && x < originX + sizeX + margin
				&& y >= originY - margin && y < originY + sizeY + margin
				&& z >= originZ - margin && z < originZ + sizeZ + margin;
	}

	/** True if every block of section {@code s} is inside the region. */
	public boolean containsSection(SectionPos s) {
		int x = s.x() * SECTION_SIZE, y = s.y() * SECTION_SIZE, z = s.z() * SECTION_SIZE;
		return x >= originX && x + SECTION_SIZE - 1 <= maxX() && y >= originY && y + SECTION_SIZE - 1 <= maxY()
				&& z >= originZ && z + SECTION_SIZE - 1 <= maxZ();
	}

	/** True if the region reaches into the 16x16 chunk column at chunk coordinates (cx, cz). */
	public boolean touchesChunk(int cx, int cz) {
		return Math.floorDiv(originX, SECTION_SIZE) <= cx && cx <= Math.floorDiv(maxX(), SECTION_SIZE)
				&& Math.floorDiv(originZ, SECTION_SIZE) <= cz && cz <= Math.floorDiv(maxZ(), SECTION_SIZE);
	}

	/** Chunk columns (cx, cz) the region touches, packed as {@code (long) cx << 32 | (cz & 0xFFFFFFFFL)}. */
	public java.util.Set<Long> chunks() {
		java.util.Set<Long> out = new java.util.HashSet<>();
		for (int cx = Math.floorDiv(originX, SECTION_SIZE); cx <= Math.floorDiv(maxX(), SECTION_SIZE); cx++) {
			for (int cz = Math.floorDiv(originZ, SECTION_SIZE); cz <= Math.floorDiv(maxZ(), SECTION_SIZE); cz++) {
				out.add(packChunk(cx, cz));
			}
		}
		return out;
	}

	public static long packChunk(int cx, int cz) {
		return (long) cx << 32 | (cz & 0xFFFFFFFFL);
	}

	public Region withOrigin(int x, int y, int z) {
		return new Region(x, y, z, sizeX, sizeY, sizeZ);
	}

	/** Section coordinates (block coordinate >> 4) of every 16x16x16 section the region touches. */
	public List<SectionPos> sections() {
		List<SectionPos> out = new ArrayList<>();
		for (int sy = Math.floorDiv(originY, SECTION_SIZE); sy <= Math.floorDiv(maxY(), SECTION_SIZE); sy++) {
			for (int sz = Math.floorDiv(originZ, SECTION_SIZE); sz <= Math.floorDiv(maxZ(), SECTION_SIZE); sz++) {
				for (int sx = Math.floorDiv(originX, SECTION_SIZE); sx <= Math.floorDiv(maxX(), SECTION_SIZE); sx++) {
					out.add(new SectionPos(sx, sy, sz));
				}
			}
		}
		return out;
	}

	@Override
	public String toString() {
		return "(" + originX + ", " + originY + ", " + originZ + ")..(" + maxX() + ", " + maxY() + ", " + maxZ() + ") "
				+ sizeX + "x" + sizeY + "x" + sizeZ;
	}

	public record SectionPos(int x, int y, int z) {}
}
