package com.mcartable;

import com.mcartable.region.Region;
import com.mcartable.region.RegionScanner;
import com.mcartable.settings.Settings;
import net.minecraft.commands.arguments.IntegerArgument;
import net.minecraft.commands.arguments.StringArgument;
import com.mojang.brigadier.context.CommandContext;
import com.mojang.brigadier.exceptions.CommandSyntaxException;
import com.mojang.brigadier.exceptions.SimpleCommandExceptionType;
import com.mojang.brigadier.suggestion.SuggestionProvider;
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
		instance = this;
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

		CommandRegistrationCallback.EVENT.register((dispatcher, registryAccess, environment) -> registerCommands(dispatcher));
	}

	/** Adds {@code /artable}. Separate so a test can build the whole command tree. */
	void registerCommands(com.mojang.brigadier.CommandDispatcher<CommandSourceStack> dispatcher) {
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
								.then(Commands.argument("pos", BlockPosArgument.blockPos()).executes(this::setOrigin)))
						.then(Commands.literal("settings").executes(this::listSettings))
						.then(Commands.literal("get")
								.then(Commands.argument("key", StringArgument.word()).suggests(SETTING_KEYS).executes(ctx -> {
									Settings.Setting s = setting(ctx);
									ctx.getSource().sendSuccess(() -> Component.literal(s.key() + " = " + s.shown(config)), false);
									return 1;
								})))
						.then(Commands.literal("set")
								.then(Commands.argument("key", StringArgument.word()).suggests(SETTING_KEYS)
										.then(Commands.argument("value", StringArgument.greedyString()).executes(ctx ->
												change(ctx, setting(ctx).key(), StringArgument.getString(ctx, "value"))))))
						.then(Commands.literal("password")
								.then(Commands.literal("set").then(Commands.argument("password", StringArgument.greedyString())
										.executes(ctx -> change(ctx, Settings.PASSWORD, StringArgument.getString(ctx, "password")))))
								.then(Commands.literal("clear").executes(ctx -> change(ctx, Settings.PASSWORD, "")))
								.then(Commands.literal("show").executes(ctx -> {
									// only to whoever asked, never to the other operators or the log
									ctx.getSource().sendSuccess(() -> Component.literal(config.viewerToken.isEmpty()
											? "No viewer password: editing is off" : "Viewer password: " + config.viewerToken), false);
									return 1;
								})))
						.then(Commands.literal("area")
								.then(Commands.literal("here").executes(this::areaHere))
								.then(Commands.literal("size")
										.then(Commands.argument("width", IntegerArgument.integer(1, 256))
												.then(Commands.argument("height", IntegerArgument.integer(1, 256))
														.then(Commands.argument("depth", IntegerArgument.integer(1, 256))
																.executes(this::areaSize)))))));
	}

	/** Setting names, suggested by the server (the game refuses plain Brigadier suggestion lambdas). */
	private static final SuggestionProvider<CommandSourceStack> SETTING_KEYS = net.minecraft.commands.suggestions.SuggestionProviders.serverOnly(
			(server, ctx, builder) -> {
				String typed = builder.getRemainingLowerCase();
				for (String key : Settings.keys()) {
					if (key.toLowerCase(java.util.Locale.ROOT).startsWith(typed)) {
						builder.suggest(key);
					}
				}
				return builder.buildFuture();
			});

	private static volatile ArTableMod instance;

	/** The running mod, for the settings screen in single player. */
	public static ArTableMod instance() {
		return instance;
	}

	private Settings.Setting setting(CommandContext<CommandSourceStack> ctx) throws CommandSyntaxException {
		String key = StringArgument.getString(ctx, "key");
		Settings.Setting s = Settings.find(key);
		if (s == null) {
			throw new SimpleCommandExceptionType(Component.literal("No setting '" + key + "'. Try /artable settings")).create();
		}
		return s;
	}

	private int change(CommandContext<CommandSourceStack> ctx, String key, String value) {
		try {
			Settings.Setting s = Settings.find(key);
			change(key, value);
			// tell the other operators what changed, but never the password itself
			ctx.getSource().sendSuccess(() -> Component.literal("AR Table: " + s.label() + " is now " + s.shown(config)), true);
			return 1;
		} catch (IllegalArgumentException e) {
			ctx.getSource().sendFailure(Component.literal(e.getMessage()));
			return 0;
		}
	}

	/**
	 * Changes one setting, saves the config and makes it take effect. Throws {@link IllegalArgumentException}
	 * if the value is not allowed. Server thread.
	 */
	public String change(String key, String value) {
		Settings.Setting s = Settings.find(key);
		if (s == null) {
			throw new IllegalArgumentException("No setting '" + key + "'");
		}
		String stored = Settings.set(config, s, value);
		config.save(configFile);
		if (streamer != null) {
			streamer.applySettings(java.util.EnumSet.of(s.effect()));
		}
		LOGGER.info("Setting {} changed in game", s.key());
		return stored;
	}

	/** Every setting's current value, password included (for the host's own settings screen). Server thread. */
	public Map<String, String> values() {
		Map<String, String> out = new java.util.LinkedHashMap<>();
		for (Settings.Setting s : Settings.ALL) {
			out.put(s.key(), s.getter().apply(config));
		}
		return out;
	}

	/** Centres the default area on a position in a level (see {@link Settings#centreOn}). Server thread. */
	public Region centreAreaOn(ServerLevel level, BlockPos pos) {
		Region region = Settings.centreOn(config, pos.getX(), pos.getY(), pos.getZ());
		config.dimension = level.dimension().identifier().toString();
		config.save(configFile);
		if (streamer != null) {
			streamer.regionChanged();
		}
		return region;
	}

	private int listSettings(CommandContext<CommandSourceStack> ctx) {
		StringBuilder text = new StringBuilder("AR Table settings (change with /artable set <name> <value>):");
		String group = "";
		for (Settings.Setting s : Settings.ALL) {
			if (!s.group().equals(group)) {
				group = s.group();
				text.append("\n").append(group).append(":");
			}
			text.append("\n  ").append(s.key()).append(" = ").append(s.shown(config));
		}
		ctx.getSource().sendSuccess(() -> Component.literal(text.toString()), false);
		return 1;
	}

	private int areaHere(CommandContext<CommandSourceStack> ctx) {
		Region region = centreAreaOn(ctx.getSource().getLevel(), BlockPos.containing(ctx.getSource().getPosition()));
		ctx.getSource().sendSuccess(() -> Component.literal("AR Table default area is now " + region + " in " + config.dimension), true);
		return 1;
	}

	private int areaSize(CommandContext<CommandSourceStack> ctx) {
		int w = IntegerArgument.getInteger(ctx, "width"), h = IntegerArgument.getInteger(ctx, "height"),
				d = IntegerArgument.getInteger(ctx, "depth");
		int ow = config.sizeX, oh = config.sizeY, od = config.sizeZ;
		config.sizeX = w;
		config.sizeY = h;
		config.sizeZ = d;
		try {
			config.region();
		} catch (IllegalArgumentException e) {
			config.sizeX = ow;
			config.sizeY = oh;
			config.sizeZ = od;
			ctx.getSource().sendFailure(Component.literal("That area is not allowed: " + e.getMessage()));
			return 0;
		}
		config.save(configFile);
		if (streamer != null) {
			streamer.regionChanged();
		}
		ctx.getSource().sendSuccess(() -> Component.literal("AR Table default area is now " + config.region()), true);
		return 1;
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
