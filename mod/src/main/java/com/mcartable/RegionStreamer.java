package com.mcartable;

import com.mcartable.head.HeadManager;
import com.mcartable.net.RegionSource;
import com.mcartable.net.StreamServer;
import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;
import com.mojang.brigadier.exceptions.CommandSyntaxException;
import net.minecraft.commands.arguments.blocks.BlockStateParser;
import net.minecraft.core.BlockPos;
import net.minecraft.core.Direction;
import net.minecraft.world.InteractionResult;
import net.minecraft.world.item.BlockItem;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.context.BlockPlaceContext;
import net.minecraft.world.phys.BlockHitResult;
import net.minecraft.world.phys.Vec3;
import net.minecraft.core.registries.Registries;
import net.minecraft.resources.Identifier;
import net.minecraft.resources.ResourceKey;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.level.Level;
import net.minecraft.world.level.block.state.BlockState;

import java.net.InetSocketAddress;
import java.util.ArrayList;
import java.util.List;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Connects the running Minecraft server to the {@link StreamServer}: reads blocks for snapshots,
 * collects block changes inside the region and sends them once per tick, and moves the viewers' floating heads.
 */
public final class RegionStreamer implements RegionSource {
	/** More changes than this in one tick are sent as a full resnapshot instead. */
	private static final int MAX_UPDATES_PER_TICK = 4096;

	private static volatile RegionStreamer active;

	private final MinecraftServer server;
	private final ArTableConfig config;
	private final StreamServer streamServer;
	private final HeadManager heads;
	private final Set<Long> pending = ConcurrentHashMap.newKeySet();
	private final BlockPos.MutableBlockPos cursor = new BlockPos.MutableBlockPos();
	private volatile ServerLevel level;
	private volatile Region region;
	private int ticksSincePlayers;
	private final List<Protocol.CatalogTab> catalog;

	private RegionStreamer(MinecraftServer server, ArTableConfig config, String minecraftVersion, String modVersion) {
		this.server = server;
		this.config = config;
		refreshRegion();
		this.heads = config.headEnabled ? new HeadManager(config.headPolicy(), config.headSkin, config.headYawOffset) : null;
		this.streamServer = new StreamServer(new InetSocketAddress(config.bindAddress, config.port), server,
				this, "artable " + modVersion, minecraftVersion);
		this.streamServer.setViewerToken(config.viewerToken);
		this.catalog = BlockCatalog.build(server, config.editDeniedBlocks);
		this.streamServer.setTextures(com.mcartable.textures.TextureLibrary.create(config.textureSources,
				RegionStreamer.class.getClassLoader(), minecraftVersion));
	}

	/** Starts the WebSocket server. Returns null (and logs) if it could not bind. */
	public static RegionStreamer start(MinecraftServer server, ArTableConfig config, String minecraftVersion, String modVersion) {
		RegionStreamer streamer = new RegionStreamer(server, config, minecraftVersion, modVersion);
		try {
			streamer.streamServer.startAndWait(5000);
		} catch (Exception e) {
			ArTableMod.LOGGER.error("Could not start viewer server on {}:{}. Is the port in use? Change 'port' in config/artable.json.",
					config.bindAddress, config.port, e);
			try {
				streamer.streamServer.stop(0);
			} catch (InterruptedException ignored) {
				Thread.currentThread().interrupt();
			}
			return null;
		}
		active = streamer;
		return streamer;
	}

	public void stop() {
		if (active == this) {
			active = null;
		}
		if (heads != null) {
			heads.removeAll();
		}
		try {
			streamServer.stop(1000);
		} catch (InterruptedException e) {
			Thread.currentThread().interrupt();
		}
		ArTableMod.LOGGER.info("Viewer WebSocket server stopped");
	}

	/** Called by {@code LevelChunkMixin} for every block state change, on any level. */
	public static void onBlockChanged(Level level, BlockPos pos) {
		RegionStreamer s = active;
		if (s != null && level == s.level && s.region.contains(pos.getX(), pos.getY(), pos.getZ())) {
			s.pending.add(pos.asLong());
		}
	}

	/** Moves the floating heads and sends the block changes collected during this tick. Call at the end of each server tick. */
	public void tick() {
		if (heads != null) {
			heads.tick(level, region, streamServer.viewerPoses());
		}
		flush();
		if (config.playersEnabled && ++ticksSincePlayers >= Math.max(1, config.playersIntervalTicks)) {
			ticksSincePlayers = 0;
			streamServer.broadcastEntities(nearbyPlayers());
		}
	}

	/** Players (not spectators or invisible ones) in the streamed level near the region. */
	private List<Protocol.PlayerInfo> nearbyPlayers() {
		Region r = region;
		List<Protocol.PlayerInfo> out = new ArrayList<>();
		for (ServerPlayer p : level.players()) {
			if (p.isSpectator() || p.isInvisible() || !r.near(p.getX(), p.getY(), p.getZ(), Math.max(0, config.playersMargin))) {
				continue;
			}
			out.add(new Protocol.PlayerInfo(p.getUUID().toString(), p.getGameProfile().name(), p.getX(), p.getY(), p.getZ(),
					p.getYRot(), p.getYHeadRot(), p.getXRot(), p.isCrouching()));
		}
		return out;
	}

	/** True for a floating head saved in the world by an earlier run; those are not loaded again. */
	public static boolean isLeftoverHead(Entity entity) {
		if (!entity.entityTags().contains(HeadManager.TAG)) {
			return false;
		}
		RegionStreamer s = active;
		return s == null || s.heads == null || s.heads.isLeftover(entity);
	}

	private void flush() {
		if (pending.isEmpty()) {
			return;
		}
		List<Long> positions = new ArrayList<>(pending);
		pending.removeAll(positions);
		if (positions.size() > MAX_UPDATES_PER_TICK) {
			streamServer.resendFullState();
			return;
		}
		List<Protocol.BlockChange> changes = new ArrayList<>(positions.size());
		for (long packed : positions) {
			BlockPos pos = BlockPos.of(packed);
			changes.add(new Protocol.BlockChange(pos.getX(), pos.getY(), pos.getZ(), stateAt(pos.getX(), pos.getY(), pos.getZ())));
		}
		streamServer.broadcastBlockUpdates(changes);
	}

	/** Re-reads the region from config and resends everything to viewers. Call on the server thread. */
	public void regionChanged() {
		refreshRegion();
		pending.clear();
		streamServer.resendFullState();
	}

	private void refreshRegion() {
		ResourceKey<Level> key = ResourceKey.create(Registries.DIMENSION, Identifier.parse(config.dimension));
		ServerLevel l = server.getLevel(key);
		if (l == null) {
			ArTableMod.LOGGER.error("Dimension {} not found, streaming the overworld instead", config.dimension);
			l = server.overworld();
		}
		level = l;
		region = config.region();
	}

	public int viewerCount() {
		return streamServer.viewerCount();
	}

	public String address() {
		return "ws://" + config.bindAddress + ":" + config.port;
	}

	// ---- RegionSource (server thread) ----

	@Override
	public String dimension() {
		return level.dimension().identifier().toString();
	}

	@Override
	public Region region() {
		return region;
	}

	@Override
	public String stateAt(int x, int y, int z) {
		return BlockStateParser.serialize(level.getBlockState(cursor.set(x, y, z)));
	}

	@Override
	public List<Protocol.CatalogTab> catalog() {
		return catalog;
	}

	/** Applies a viewer's break or place after checking it. Server thread. */
	@Override
	public String applyEdit(Protocol.Edit edit) {
		if (!region.contains(edit.x(), edit.y(), edit.z())) {
			return "outside the region";
		}
		BlockPos pos = new BlockPos(edit.x(), edit.y(), edit.z());
		if (!level.isLoaded(pos)) {
			return "that part of the world is not loaded";
		}
		BlockState current = level.getBlockState(pos);
		if (Protocol.BREAK.equals(edit.action())) {
			if (current.isAir()) {
				return null;
			}
			if (denied(current)) {
				return blockId(current) + " cannot be broken from the table";
			}
			level.destroyBlock(pos, false);
			return null;
		}
		BlockState state;
		try {
			state = BlockStateParser.parseForBlock(level.registryAccess().lookupOrThrow(Registries.BLOCK), edit.state(), false).blockState();
		} catch (CommandSyntaxException e) {
			return "unknown block state '" + edit.state() + "'";
		}
		if (denied(state)) {
			return blockId(state) + " cannot be placed from the table";
		}
		if (edit.placement() != null && state.getBlock().asItem() instanceof BlockItem item) {
			return placeLikeTheGame(edit.placement(), pos, item, state);
		}
		if (!current.canBeReplaced()) {
			return "there is already a block there";
		}
		level.setBlock(pos, state, 3); // 3 = update neighbours and send to clients
		return null;
	}

	/**
	 * Places a block with the game's own placement code, as if a player had clicked the face the viewer
	 * pointed at while looking the way the viewer pointed: the block's orientation, slab half, wall or floor
	 * torch, the second half of doors and beds and so on all come out as in the game, and it refuses spots
	 * the block cannot survive in or that an entity is standing in.
	 */
	private String placeLikeTheGame(Protocol.Placement placement, BlockPos pos, BlockItem item, BlockState state) {
		Direction face = Direction.byName(placement.face());
		BlockPos clicked = pos.relative(face.getOpposite());
		Vec3 faceCentre = Vec3.atCenterOf(clicked).add(face.getUnitVec3().scale(0.5));
		Vec3 hit = faceCentre;
		if (placement.hasHit()) {
			Vec3 sent = new Vec3(placement.hitX(), placement.hitY(), placement.hitZ());
			if (sent.distanceToSqr(faceCentre) <= 1.0) {
				hit = sent; // on or near the face; anything else is ignored
			}
		}
		BlockPlaceContext context = new ViewerPlaceContext(level, new ItemStack(item),
				new BlockHitResult(hit, face, clicked, false), placement.yaw(), placement.pitch());
		context = item.updatePlacementContext(context);
		if (context == null) {
			return blockId(state) + " cannot be placed there";
		}
		BlockPos target = context.getClickedPos(); // the clicked block itself if it is replaceable (tall grass)
		if (!region.contains(target.getX(), target.getY(), target.getZ())) {
			return "outside the region";
		}
		if (!level.isLoaded(target)) {
			return "that part of the world is not loaded";
		}
		if (!context.canPlace()) {
			return "there is already a block there";
		}
		InteractionResult result = item.place(context);
		return result.consumesAction() ? null : blockId(state) + " cannot be placed there";
	}

	private boolean denied(BlockState state) {
		return config.editDeniedBlocks.contains(blockId(state));
	}

	/** "minecraft:oak_stairs[facing=north,...]" -> "minecraft:oak_stairs" */
	private static String blockId(BlockState state) {
		String s = BlockStateParser.serialize(state);
		int bracket = s.indexOf('[');
		return bracket < 0 ? s : s.substring(0, bracket);
	}
}
