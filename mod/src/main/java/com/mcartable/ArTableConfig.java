package com.mcartable;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonParseException;
import com.mcartable.head.HeadPolicy;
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

	/**
	 * Password a viewer must send to break and place blocks. Empty (the default) turns editing off;
	 * viewers can always watch. Anyone on the network who knows it can edit the region.
	 */
	public String viewerToken = "";
	/**
	 * Resource packs (zip or folder) or a Minecraft client jar to take block textures from, first wins. The
	 * game's own textures are used after these when the mod runs in a client; textures are never shipped.
	 */
	public java.util.List<String> textureSources = new java.util.ArrayList<>();
	/** Blocks viewers may not place or break. */
	public java.util.List<String> editDeniedBlocks = new java.util.ArrayList<>(java.util.List.of(
			"minecraft:bedrock", "minecraft:barrier", "minecraft:light", "minecraft:command_block",
			"minecraft:chain_command_block", "minecraft:repeating_command_block", "minecraft:structure_block",
			"minecraft:structure_void", "minecraft:jigsaw", "minecraft:test_block", "minecraft:test_instance_block",
			"minecraft:spawner", "minecraft:trial_spawner", "minecraft:vault", "minecraft:end_portal",
			"minecraft:end_portal_frame", "minecraft:end_gateway", "minecraft:nether_portal", "minecraft:tnt"));

	/** Show a floating player head where each viewer's device is. */
	public boolean headEnabled = true;
	/** Player name whose skin the head wears; empty for the default head. */
	public String headSkin = "";
	/** Poses further than this outside the region (blocks, any axis) are ignored. */
	public int headMaxDistance = 64;
	/** The head disappears when a viewer sends no pose for this long. */
	public double headTimeoutSeconds = 3;
	/** Head size limits in blocks. The viewer sends a size that matches its table scale. */
	public double headMinSize = 1;
	public double headMaxSize = 24;
	/** Head size when the viewer does not send one. */
	public double headDefaultSize = 8;
	/** Added to the head's yaw, in degrees, in case the model faces the wrong way. */
	public float headYawOffset = 0;

	/** Send the other players near the region to viewers, which show them as tiny figures on the table. */
	public boolean playersEnabled = true;
	/** Players up to this many blocks outside the region are shown too (they stand at the table's edge). */
	public int playersMargin = 2;
	/** Game ticks between player updates: 2 is 10 a second. Viewers smooth the movement in between. */
	public int playersIntervalTicks = 2;
	/**
	 * Also send animals, monsters, dropped items, boats and minecarts near the region (with the players, needs
	 * {@code playersEnabled}). In single player they come with the game's own models and textures.
	 */
	public boolean mobsEnabled = true;
	/** At most this many of those per viewer. */
	public int maxMobs = 128;
	/**
	 * Draw players with their own skins. Skins are downloaded from Mojang's texture server (as the game does);
	 * players without one get the game's default skins, read from the game files.
	 */
	public boolean playerSkins = true;

	/**
	 * Viewers with the password may move and resize their own area from the headset, up to this many blocks
	 * wide (x and z) and tall. Their areas' chunks stay loaded while they watch. Bigger areas cost the
	 * headset more to draw.
	 */
	public int maxRegionWidth = 64;
	public int maxRegionHeight = 64;

	public Region region() {
		return new Region(originX, originY, originZ, sizeX, sizeY, sizeZ);
	}

	public HeadPolicy headPolicy() {
		return new HeadPolicy(headMaxDistance, Math.round(headTimeoutSeconds * 1000), headMinSize, headMaxSize, headDefaultSize);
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
					config.headPolicy(); // and head settings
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
