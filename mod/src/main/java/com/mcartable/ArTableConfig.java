package com.mcartable;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonParseException;
import com.mcartable.region.Region;

import java.io.IOException;
import java.io.Reader;
import java.io.Writer;
import java.nio.file.Files;
import java.nio.file.Path;

/** Plain config stored as JSON in {@code config/artable.json}. */
public final class ArTableConfig {
	private static final Gson GSON = new GsonBuilder().setPrettyPrinting().create();

	public String dimension = "minecraft:overworld";
	public int originX = 0;
	public int originY = 64;
	public int originZ = 0;
	public int sizeX = 32;
	public int sizeY = 32;
	public int sizeZ = 32;
	/** Scan and log the region once when the server has started. */
	public boolean scanOnStart = true;
	/** Address the viewer WebSocket server binds to. 0.0.0.0 lets a phone on the same network connect. */
	public String bindAddress = "0.0.0.0";
	public int port = 8765;

	public Region region() {
		return new Region(originX, originY, originZ, sizeX, sizeY, sizeZ);
	}

	public void setOrigin(int x, int y, int z) {
		originX = x;
		originY = y;
		originZ = z;
	}

	public static ArTableConfig load(Path file) {
		if (Files.exists(file)) {
			try (Reader reader = Files.newBufferedReader(file)) {
				ArTableConfig config = GSON.fromJson(reader, ArTableConfig.class);
				if (config != null) {
					config.region(); // validate size
					config.save(file); // write any options added since the file was created
					return config;
				}
			} catch (IOException | JsonParseException | IllegalArgumentException e) {
				ArTableMod.LOGGER.error("Could not read {}, using defaults", file, e);
				return new ArTableConfig();
			}
		}
		ArTableConfig config = new ArTableConfig();
		config.save(file);
		return config;
	}

	public void save(Path file) {
		try {
			Files.createDirectories(file.getParent());
			try (Writer writer = Files.newBufferedWriter(file)) {
				GSON.toJson(this, writer);
			}
		} catch (IOException e) {
			ArTableMod.LOGGER.error("Could not write {}", file, e);
		}
	}
}
