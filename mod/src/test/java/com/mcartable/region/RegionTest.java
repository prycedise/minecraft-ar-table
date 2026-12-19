package com.mcartable.region;

import org.junit.jupiter.api.Test;

import java.util.ArrayList;
import java.util.List;

import static org.junit.jupiter.api.Assertions.*;

class RegionTest {
	@Test
	void boundsAndContains() {
		Region r = new Region(10, 64, -5, 32, 32, 32);
		assertEquals(41, r.maxX());
		assertEquals(95, r.maxY());
		assertEquals(26, r.maxZ());
		assertEquals(32768, r.volume());
		assertTrue(r.contains(10, 64, -5));
		assertTrue(r.contains(41, 95, 26));
		assertFalse(r.contains(42, 64, 0));
		assertFalse(r.contains(10, 63, 0));
	}

	@Test
	void nearWithMargin() {
		Region r = new Region(10, 64, -5, 32, 32, 32);
		assertTrue(r.near(10, 64, -5, 0));
		assertTrue(r.near(41.99, 95.99, 26.99, 0));
		assertFalse(r.near(42, 70, 0, 0), "the far face is exclusive");
		assertTrue(r.near(43.5, 70, 0, 2));
		assertFalse(r.near(44.1, 70, 0, 2));
		assertTrue(r.near(10, 62.5, -7, 2));
	}

	@Test
	void rejectsNonPositiveSize() {
		assertThrows(IllegalArgumentException.class, () -> new Region(0, 0, 0, 0, 1, 1));
	}

	@Test
	void alignedRegionTouchesEightSections() {
		assertEquals(8, new Region(0, 64, 0, 32, 32, 32).sections().size());
	}

	@Test
	void unalignedRegionTouchesTwentySevenSections() {
		List<Region.SectionPos> sections = new Region(-8, 60, 8, 32, 32, 32).sections();
		assertEquals(27, sections.size());
		assertTrue(sections.contains(new Region.SectionPos(-1, 3, 0)));
		assertTrue(sections.contains(new Region.SectionPos(1, 5, 2)));
	}

	@Test
	void scannerVisitsEveryBlockOnceAndCounts() {
		Region r = new Region(0, 0, 0, 4, 3, 2);
		List<RegionScanner.Block> visited = new ArrayList<>();
		RegionScanner.Result result = RegionScanner.scan(r,
				(x, y, z) -> y == 0 ? "minecraft:stone" : "minecraft:air",
				visited::add);

		assertEquals(24, visited.size());
		assertEquals(8, result.counts().get("minecraft:stone"));
		assertEquals(16, result.counts().get("minecraft:air"));
		assertEquals("minecraft:air", result.sortedCounts().get(0).getKey());
		// x fastest, then z, then y
		assertEquals(new RegionScanner.Block(1, 0, 0, "minecraft:stone"), visited.get(1));
		assertEquals(new RegionScanner.Block(0, 0, 1, "minecraft:stone"), visited.get(4));
		assertEquals(new RegionScanner.Block(0, 1, 0, "minecraft:air"), visited.get(8));
	}
}
