package com.mcartable.protocol;

import com.mcartable.region.Region;
import com.mcartable.region.RegionScanner.BlockReader;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/**
 * One 16x16x16 section as a palette of block state strings plus run-length encoded palette indices.
 * <p>
 * Blocks are ordered x fastest, then z, then y: local index {@code (ly * 16 + lz) * 16 + lx}.
 * {@code runs} is a flat list of pairs {@code [length, paletteIndex, length, paletteIndex, ...]}
 * whose lengths add up to 4096. Positions outside the streamed region are encoded as {@link #AIR}.
 */
public record SectionSnapshot(int x, int y, int z, List<String> palette, int[] runs) {
	public static final int SIZE = 16;
	public static final int VOLUME = SIZE * SIZE * SIZE;
	public static final String AIR = "minecraft:air";

	public static int localIndex(int lx, int ly, int lz) {
		return (ly * SIZE + lz) * SIZE + lx;
	}

	/** Reads one section of the world. Only positions inside {@code region} are passed to {@code reader}. */
	public static SectionSnapshot encode(Region region, Region.SectionPos section, BlockReader reader) {
		List<String> palette = new ArrayList<>();
		Map<String, Integer> paletteIndex = new HashMap<>();
		List<Integer> runs = new ArrayList<>();
		int baseX = section.x() * SIZE, baseY = section.y() * SIZE, baseZ = section.z() * SIZE;

		int current = -1;
		int length = 0;
		for (int ly = 0; ly < SIZE; ly++) {
			for (int lz = 0; lz < SIZE; lz++) {
				for (int lx = 0; lx < SIZE; lx++) {
					int wx = baseX + lx, wy = baseY + ly, wz = baseZ + lz;
					String state = region.contains(wx, wy, wz) ? reader.stateAt(wx, wy, wz) : AIR;
					int index = paletteIndex.computeIfAbsent(state, s -> {
						palette.add(s);
						return palette.size() - 1;
					});
					if (index == current) {
						length++;
					} else {
						if (length > 0) {
							runs.add(length);
							runs.add(current);
						}
						current = index;
						length = 1;
					}
				}
			}
		}
		runs.add(length);
		runs.add(current);
		return new SectionSnapshot(section.x(), section.y(), section.z(), List.copyOf(palette),
				runs.stream().mapToInt(Integer::intValue).toArray());
	}

	/** Expands the runs into 4096 palette indices, validating them on the way. */
	public int[] decodeIndices() throws ProtocolException {
		if (runs.length % 2 != 0) {
			throw new ProtocolException("indices must contain [length, paletteIndex] pairs");
		}
		int[] out = new int[VOLUME];
		int pos = 0;
		for (int i = 0; i < runs.length; i += 2) {
			int length = runs[i];
			int index = runs[i + 1];
			if (length <= 0 || pos + length > VOLUME) {
				throw new ProtocolException("bad run length " + length + " at block " + pos);
			}
			if (index < 0 || index >= palette.size()) {
				throw new ProtocolException("palette index " + index + " out of range (palette size " + palette.size() + ")");
			}
			java.util.Arrays.fill(out, pos, pos + length, index);
			pos += length;
		}
		if (pos != VOLUME) {
			throw new ProtocolException("runs cover " + pos + " blocks, expected " + VOLUME);
		}
		return out;
	}
}
