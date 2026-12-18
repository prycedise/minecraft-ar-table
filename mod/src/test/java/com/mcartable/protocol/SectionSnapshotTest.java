package com.mcartable.protocol;

import com.mcartable.region.Region;
import org.junit.jupiter.api.Test;

import static org.junit.jupiter.api.Assertions.*;

class SectionSnapshotTest {
	@Test
	void uniformSectionIsOneRun() throws Exception {
		Region region = new Region(0, 0, 0, 16, 16, 16);
		SectionSnapshot s = SectionSnapshot.encode(region, new Region.SectionPos(0, 0, 0), (x, y, z) -> "minecraft:stone");
		assertEquals(java.util.List.of("minecraft:stone"), s.palette());
		assertArrayEquals(new int[] {4096, 0}, s.runs());
	}

	@Test
	void layersEncodeInYOrder() throws Exception {
		Region region = new Region(0, 0, 0, 16, 16, 16);
		SectionSnapshot s = SectionSnapshot.encode(region, new Region.SectionPos(0, 0, 0),
				(x, y, z) -> y == 0 ? "minecraft:bedrock" : y < 3 ? "minecraft:dirt" : "minecraft:air");
		// one layer is 256 blocks
		assertArrayEquals(new int[] {256, 0, 512, 1, 3328, 2}, s.runs());
		assertEquals(java.util.List.of("minecraft:bedrock", "minecraft:dirt", "minecraft:air"), s.palette());
	}

	@Test
	void decodedIndicesMatchReader() throws Exception {
		Region region = new Region(16, -64, -16, 16, 16, 16);
		Region.SectionPos pos = new Region.SectionPos(1, -4, -1);
		SectionSnapshot s = SectionSnapshot.encode(region, pos, (x, y, z) -> "minecraft:b" + ((x * 7 + y * 3 + z) & 3));
		int[] indices = s.decodeIndices();
		for (int ly = 0; ly < 16; ly++) {
			for (int lz = 0; lz < 16; lz++) {
				for (int lx = 0; lx < 16; lx++) {
					int x = 16 + lx, y = -64 + ly, z = -16 + lz;
					String expected = "minecraft:b" + ((x * 7 + y * 3 + z) & 3);
					assertEquals(expected, s.palette().get(indices[SectionSnapshot.localIndex(lx, ly, lz)]));
				}
			}
		}
	}

	@Test
	void positionsOutsideRegionAreAirAndNotRead() throws Exception {
		Region region = new Region(4, 0, 0, 2, 1, 1); // only (4,0,0) and (5,0,0)
		SectionSnapshot s = SectionSnapshot.encode(region, new Region.SectionPos(0, 0, 0), (x, y, z) -> {
			assertTrue(region.contains(x, y, z), "read outside region at " + x + "," + y + "," + z);
			return "minecraft:stone";
		});
		int[] indices = s.decodeIndices();
		assertEquals("minecraft:stone", s.palette().get(indices[SectionSnapshot.localIndex(4, 0, 0)]));
		assertEquals("minecraft:stone", s.palette().get(indices[SectionSnapshot.localIndex(5, 0, 0)]));
		assertEquals(SectionSnapshot.AIR, s.palette().get(indices[SectionSnapshot.localIndex(6, 0, 0)]));
		assertArrayEquals(new int[] {4, 0, 2, 1, 4090, 0}, s.runs());
	}
}
