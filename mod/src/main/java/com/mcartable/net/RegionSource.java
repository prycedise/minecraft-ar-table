package com.mcartable.net;

import com.mcartable.region.Region;
import com.mcartable.region.RegionScanner;

/**
 * What the stream server needs from the game. All methods are called on the server thread
 * (via the executor given to {@link StreamServer}).
 */
public interface RegionSource extends RegionScanner.BlockReader {
	String dimension();

	Region region();
}
