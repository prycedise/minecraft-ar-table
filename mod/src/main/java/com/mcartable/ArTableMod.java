package com.mcartable;

import com.mcartable.region.Region;
import com.mcartable.region.RegionScanner;
import com.mojang.brigadier.context.CommandContext;
import net.fabricmc.api.ModInitializer;
import net.fabricmc.fabric.api.command.v2.CommandRegistrationCallback;
import net.fabricmc.fabric.api.event.lifecycle.v1.ServerChunkEvents;
import net.fabricmc.fabric.api.event.lifecycle.v1.ServerEntityEvents;
import net.fabricmc.fabric.api.event.lifecycle.v1.ServerLifecycleEvents;
import net.fabricmc.fabric.api.event.lifecycle.v1.ServerTickEvents;
import net.fabricmc.loader.api.FabricLoader;
import net.minecraft.commands.CommandSourceStack;
import net.minecraft.commands.Commands;
import net.minecraft.commands.arguments.blocks.BlockStateParser;
import net.minecraft.commands.arguments.coordinates.BlockPosArgument;
import net.minecraft.core.BlockPos;
import net.minecraft.core.registries.Registries;
import net.minecraft.network.chat.Component;
import net.minecraft.resources.Identifier;
import net.minecraft.resources.ResourceKey;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.permissions.PermissionCheck;
import net.minecraft.server.permissions.Permissions;
import net.minecraft.world.level.Level;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

import java.io.BufferedWriter;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Map;

public class ArTableMod implements ModInitializer {
	public static final String MOD_ID = "artable";
	public static final Logger LOGGER = LoggerFactory.getLogger(MOD_ID);

	private static final int SUMMARY_LINES = 20;

	private Path configFile;
	private ArTableConfig config;
	private RegionStreamer streamer;

	@Override
	public void onInitialize() {
		configFile = FabricLoader.getInstance().getConfigDir().resolve(MOD_ID + ".json");
		config = ArTableConfig.load(configFile);
		LOGGER.info("AR Table loaded. Region {} in {}", config.region(), config.dimension);

		ServerLifecycleEvents.SERVER_STARTED.register(server -> {
			if (config.scanOnStart) {
				scanAndLog(server);
			}
			streamer = RegionStreamer.start(server, config, version("minecraft"), version(MOD_ID));
		});
		ServerLifecycleEvents.SERVER_STOPPING.register(server -> {
			if (streamer != null) {
				streamer.stop();
				streamer = null;
			}
		});
		ServerTickEvents.END_SERVER_TICK.register(server -> {
			if (streamer != null) {
				streamer.tick();
			}
		});
		// keeps viewers' areas loaded; registered now, while registries are still open
		RegionStreamer.registerTicketType();
		// sections that were not loaded when a viewer got its area are sent once they load
		ServerChunkEvents.CHUNK_LOAD.register((level, chunk, generated) -> RegionStreamer.onChunkLoaded(level, chunk.getPos().x(), chunk.getPos().z()));

		// floating heads saved by an earlier run (a crash skips the cleanup) are dropped instead of loaded
		ServerEntityEvents.ALLOW_LOAD.register((entity, level, reason, fresh) -> !RegionStreamer.isLeftoverHead(entity));

		CommandRegistrationCallback.EVENT.register((dispatcher, registryAccess, environment) ->
				dispatcher.register(Commands.literal("artable")
						.requires(Commands.hasPermission(new PermissionCheck.Require(Permissions.COMMANDS_GAMEMASTER)))
						.then(Commands.literal("info").executes(this::info))
						.then(Commands.literal("scan").executes(ctx -> {
							RegionScanner.Result result = scanAndLog(ctx.getSource().getServer());
							if (result == null) {
								ctx.getSource().sendFailure(Component.literal("Scan failed, see server log"));
								return 0;
							}
							ctx.getSource().sendSuccess(() -> Component.literal("Scanned " + result.region()
									+ ": " + result.distinctStates() + " distinct states. Details in server log."), false);
							return 1;
						}))
						.then(Commands.literal("origin")
								.then(Commands.argument("pos", BlockPosArgument.blockPos()).executes(this::setOrigin)))));
	}

	private int info(CommandContext<CommandSourceStack> ctx) {
		String server = streamer == null ? "viewer server not running"
				: "viewer server " + streamer.address() + ", " + streamer.viewerCount() + " viewer(s)";
		ctx.getSource().sendSuccess(() -> Component.literal("AR Table region " + config.region() + " in " + config.dimension
				+ "; " + server), false);
		return 1;
	}

	private static String version(String modId) {
		return FabricLoader.getInstance().getModContainer(modId)
				.map(c -> c.getMetadata().getVersion().getFriendlyString())
				.orElse("unknown");
	}

	private int setOrigin(CommandContext<CommandSourceStack> ctx) {
		BlockPos pos = BlockPosArgument.getBlockPos(ctx, "pos");
		config.setOrigin(pos.getX(), pos.getY(), pos.getZ());
		config.dimension = ctx.getSource().getLevel().dimension().identifier().toString();
		config.save(configFile);
		if (streamer != null) {
			streamer.regionChanged();
		}
		ctx.getSource().sendSuccess(() -> Component.literal("AR Table region is now " + config.region() + " in " + config.dimension), true);
		return 1;
	}

	/** Reads every block in the configured region, logs a summary and writes a full dump file. */
	private RegionScanner.Result scanAndLog(MinecraftServer server) {
		ResourceKey<Level> key = ResourceKey.create(Registries.DIMENSION, Identifier.parse(config.dimension));
		ServerLevel level = server.getLevel(key);
		if (level == null) {
			LOGGER.error("Dimension {} not found, cannot scan", config.dimension);
			return null;
		}

		Region region = config.region();
		Path dumpFile = FabricLoader.getInstance().getGameDir().resolve(MOD_ID).resolve("region-dump.txt");
		long start = System.nanoTime();
		BlockPos.MutableBlockPos pos = new BlockPos.MutableBlockPos();
		RegionScanner.Result result;
		try {
			Files.createDirectories(dumpFile.getParent());
			try (BufferedWriter out = Files.newBufferedWriter(dumpFile)) {
				out.write("# AR Table region dump\n# dimension " + config.dimension + "\n# region " + region + "\n# x y z state\n");
				result = RegionScanner.scan(region,
						(x, y, z) -> BlockStateParser.serialize(level.getBlockState(pos.set(x, y, z))),
						block -> {
							try {
								out.write(block.x() + " " + block.y() + " " + block.z() + " " + block.state() + "\n");
							} catch (IOException e) {
								throw new RuntimeException(e);
							}
						});
			}
		} catch (IOException | RuntimeException e) {
			LOGGER.error("Region scan failed", e);
			return null;
		}
		long ms = (System.nanoTime() - start) / 1_000_000;

		LOGGER.info("Scanned region {} in {} ({} blocks, {} sections, {} distinct states) in {} ms",
				region, config.dimension, region.volume(), region.sections().size(), result.distinctStates(), ms);
		int shown = 0;
		for (Map.Entry<String, Integer> entry : result.sortedCounts()) {
			if (shown++ == SUMMARY_LINES) {
				LOGGER.info("  ... and {} more states", result.distinctStates() - SUMMARY_LINES);
				break;
			}
			LOGGER.info("  {} x {}", String.format("%6d", entry.getValue()), entry.getKey());
		}
		LOGGER.info("Full block list written to {}", dumpFile);
		return result;
	}
}
