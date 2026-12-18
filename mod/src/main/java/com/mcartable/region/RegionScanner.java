package com.mcartable.region;

import java.util.Comparator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.function.Consumer;
import java.util.stream.Collectors;

/**
 * Walks every block of a {@link Region} through a {@link BlockReader}. Independent of
 * Minecraft classes so it can be tested with a fake world.
 */
public final class RegionScanner {
	private RegionScanner() {}

	/** Returns the block state string (e.g. {@code minecraft:oak_stairs[facing=north,...]}) at a world position. */
	@FunctionalInterface
	public interface BlockReader {
		String stateAt(int x, int y, int z);
	}

	public record Block(int x, int y, int z, String state) {}

	public record Result(Region region, Map<String, Integer> counts) {
		public int distinctStates() {
			return counts.size();
		}

		/** Counts sorted by most common first. */
		public List<Map.Entry<String, Integer>> sortedCounts() {
			return counts.entrySet().stream()
					.sorted(Map.Entry.<String, Integer>comparingByValue(Comparator.reverseOrder())
							.thenComparing(Map.Entry.comparingByKey()))
					.collect(Collectors.toList());
		}
	}

	/** Visits blocks in x-fastest, then z, then y order and returns state counts. */
	public static Result scan(Region region, BlockReader reader, Consumer<Block> visitor) {
		Map<String, Integer> counts = new LinkedHashMap<>();
		for (int y = region.originY(); y <= region.maxY(); y++) {
			for (int z = region.originZ(); z <= region.maxZ(); z++) {
				for (int x = region.originX(); x <= region.maxX(); x++) {
					String state = reader.stateAt(x, y, z);
					counts.merge(state, 1, Integer::sum);
					visitor.accept(new Block(x, y, z, state));
				}
			}
		}
		return new Result(region, counts);
	}
}
