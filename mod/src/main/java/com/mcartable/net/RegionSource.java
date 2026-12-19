package com.mcartable.net;

import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;
import com.mcartable.region.RegionScanner;

/**
 * What the stream server needs from the game. All methods are called on the server thread
 * (via the executor given to {@link StreamServer}).
 */
public interface RegionSource extends RegionScanner.BlockReader {
	String dimension();

	/** The default area, which viewers see until they ask for another. */
	Region region();

	/**
	 * Applies a viewer's edit, which must be inside {@code region} (that viewer's area). Returns null if it
	 * was applied, otherwise why not (sent back to the viewer).
	 */
	default String applyEdit(Protocol.Edit edit, Region region) {
		return "edits are not supported";
	}

	/**
	 * The areas connected viewers are looking at changed (each listed once). The game keeps their chunks
	 * loaded and reports block changes inside any of them.
	 */
	default void watchedRegionsChanged(java.util.List<Region> regions) {}

	/** The blocks viewers may place, by tab, for their inventory. Empty if there is none. */
	default java.util.List<Protocol.CatalogTab> catalog() {
		return java.util.List.of();
	}
}
