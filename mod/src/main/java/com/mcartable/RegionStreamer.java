package com.mcartable;

import com.mcartable.head.HeadManager;
import com.mcartable.net.RegionSource;
import com.mcartable.net.StreamServer;
import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;
import com.mcartable.region.RegionLimits;
import com.mojang.brigadier.exceptions.CommandSyntaxException;
import net.minecraft.core.Registry;
import net.minecraft.core.registries.BuiltInRegistries;
import net.minecraft.server.level.TicketType;
import net.minecraft.world.level.ChunkPos;
import net.minecraft.world.level.chunk.LevelChunk;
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
	private volatile HeadManager heads;
	private final Set<Long> pending = ConcurrentHashMap.newKeySet();
	private final BlockPos.MutableBlockPos cursor = new BlockPos.MutableBlockPos();
	private volatile ServerLevel level;
	private volatile Region region;
	/** The areas viewers watch (from the stream server); block changes are collected inside these. */
	private volatile List<Region> watched = List.of();
	/** Chunks (packed x, z) holding a viewer ticket, and those that loaded this tick. Server thread. */
	private final Set<Long> ticketed = new java.util.HashSet<>();
	private final Set<Long> loadedChunks = new java.util.LinkedHashSet<>();
	private int ticksSincePlayers;
	private int ticksSinceList;
	private final List<Protocol.CatalogTab> catalog;

	private RegionStreamer(MinecraftServer server, ArTableConfig config, String minecraftVersion, String modVersion) {
		this.server = server;
		this.config = config;
		refreshRegion();
		this.heads = config.headEnabled ? new HeadManager(config.headPolicy(), config.headSkin, config.headYawOffset) : null;
		this.streamServer = new StreamServer(new InetSocketAddress(config.bindAddress, config.port), server,
				this, "artable " + modVersion, minecraftVersion);
		this.streamServer.setViewerToken(config.viewerToken);
		this.streamServer.setRegionLimits(limits());
		this.catalog = BlockCatalog.build(server, config.editDeniedBlocks);
		this.streamServer.setTextures(com.mcartable.textures.TextureLibrary.create(config.textureSources,
				RegionStreamer.class.getClassLoader(), minecraftVersion));
		this.skins = createSkins();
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
		setTickets(Set.of());
		try {
			streamServer.stop(1000);
		} catch (InterruptedException e) {
			Thread.currentThread().interrupt();
		}
		ArTableMod.LOGGER.info("Viewer WebSocket server stopped");
	}

	/** Chunk tickets that keep viewers' areas loaded (and ticking, so they stay live). Not saved with the world. */
	private static TicketType viewerTicket;
	/** Loads the area's chunks fully (radius 1 makes them tick; their neighbours load as a border). */
	private static final int TICKET_RADIUS = 1;

	/** Registers {@link #viewerTicket}; call from the mod initializer, while registries are open. */
	public static void registerTicketType() {
		if (viewerTicket == null) {
			viewerTicket = Registry.register(BuiltInRegistries.TICKET_TYPE, Identifier.fromNamespaceAndPath(ArTableMod.MOD_ID, "viewer"),
					new TicketType(TicketType.NO_TIMEOUT, TicketType.FLAG_LOADING | TicketType.FLAG_SIMULATION
							| TicketType.FLAG_KEEP_DIMENSION_ACTIVE));
		}
	}

	/** Called by {@code LevelChunkMixin} for every block state change, on any level. */
	public static void onBlockChanged(Level level, BlockPos pos) {
		RegionStreamer s = active;
		if (s != null && level == s.level) {
			for (Region r : s.watched) {
				if (r.contains(pos.getX(), pos.getY(), pos.getZ())) {
					s.pending.add(pos.asLong());
					return;
				}
			}
		}
	}

	/** A chunk finished loading; viewers whose area reaches into it get its sections at the end of the tick. */
	public static void onChunkLoaded(Level level, int cx, int cz) {
		RegionStreamer s = active;
		if (s != null) {
			s.lastChunk = null;
		}
		if (s != null && level == s.level && s.ticketed.contains(Region.packChunk(cx, cz))) {
			s.loadedChunks.add(Region.packChunk(cx, cz));
		}
	}

	/** Moves the floating heads and sends the block changes collected during this tick. Call at the end of each server tick. */
	public void tick() {
		lastChunk = null; // never read a chunk object that may have unloaded since
		if (heads != null) {
			heads.tick(level, streamServer.viewerPoses());
		}
		flush();
		if (!loadedChunks.isEmpty()) {
			List<Long> chunks = new ArrayList<>(loadedChunks);
			loadedChunks.clear();
			for (long packed : chunks) {
				streamServer.resendChunk((int) (packed >> 32), (int) packed);
			}
		}
		if (config.playersEnabled && ++ticksSinceList >= 20) {
			ticksSinceList = 0;
			List<Protocol.ListedPlayer> all = new ArrayList<>();
			for (ServerPlayer p : server.getPlayerList().getPlayers()) {
				if (!p.isSpectator()) {
					all.add(new Protocol.ListedPlayer(p.getUUID().toString(), p.getGameProfile().name(),
							p.level().dimension().identifier().toString(), p.getX(), p.getY(), p.getZ()));
				}
			}
			streamServer.broadcastPlayerList(all);
		}
		if (config.playersEnabled && ++ticksSincePlayers >= Math.max(1, config.playersIntervalTicks)) {
			ticksSincePlayers = 0;
			streamServer.broadcastEntities(visiblePlayers(), config.mobsEnabled ? visibleMobs() : List.of(),
					Math.max(0, config.playersMargin), allLooks, Math.max(0, config.maxMobs));
		}
	}

	/** Players' skins, or null if turned off. */
	private com.mcartable.entities.PlayerSkins skins;

	private com.mcartable.entities.PlayerSkins createSkins() {
		return config.playerSkins
				? com.mcartable.entities.PlayerSkins.withHttp(texture -> {
					com.mcartable.textures.TextureLibrary library = streamServer.textures();
					return library == null ? null : library.png(texture);
				})
				: null;
	}

	/** Mobs' models from the game's renderers and players' skins, for the stream server. */
	private final com.mcartable.entities.EntityLooks allLooks = new com.mcartable.entities.EntityLooks() {
		@Override
		public Look lookOf(Entity entity) {
			return looks == null ? null : looks.lookOf(entity);
		}

		@Override
		public Encoded model(String key) {
			if (key.startsWith(com.mcartable.entities.PlayerSkins.PREFIX)) {
				return skins == null ? null : skins.model(key);
			}
			return looks == null ? null : looks.model(key);
		}
	};

	/** The look key for a player's skin with the layers they show, or null. */
	private String skinLook(ServerPlayer p) {
		if (skins == null) {
			return null;
		}
		int layers = 0;
		for (net.minecraft.world.entity.player.PlayerModelPart part : net.minecraft.world.entity.player.PlayerModelPart.values()) {
			if (p.isModelPartShown(part)) {
				layers |= part.getMask();
			}
		}
		String textures = null;
		for (com.mojang.authlib.properties.Property property : p.getGameProfile().properties().get("textures")) {
			textures = property.value();
			break;
		}
		return skins.lookOf(p.getUUID(), textures, layers);
	}

	/** Models from the game's renderers where the client code is there (single player); null on a dedicated server. */
	private final com.mcartable.entities.EntityLooks looks = createLooks();

	private static com.mcartable.entities.EntityLooks createLooks() {
		if (net.fabricmc.loader.api.FabricLoader.getInstance().getEnvironmentType() != net.fabricmc.api.EnvType.CLIENT) {
			return null;
		}
		try {
			// by name, so a dedicated server never loads client classes
			return (com.mcartable.entities.EntityLooks) Class.forName("com.mcartable.entities.client.ClientEntityLooks")
					.getDeclaredConstructor().newInstance();
		} catch (ReflectiveOperationException | LinkageError e) {
			ArTableMod.LOGGER.warn("Entity models are not available; viewers draw boxes instead", e);
			return null;
		}
	}

	/** Animals, monsters, dropped items, boats and minecarts near any watched area. Server thread. */
	private List<Protocol.MobInfo> visibleMobs() {
		List<Region> regions = watched;
		List<Protocol.MobInfo> out = new ArrayList<>();
		java.util.Set<java.util.UUID> alive = new java.util.HashSet<>();
		int margin = Math.max(0, config.playersMargin);
		java.util.Set<Entity> seen = java.util.Collections.newSetFromMap(new java.util.IdentityHashMap<>());
		for (Region r : regions) {
			net.minecraft.world.phys.AABB box = new net.minecraft.world.phys.AABB(r.originX() - margin, r.originY() - margin,
					r.originZ() - margin, r.originX() + r.sizeX() + margin, r.originY() + r.sizeY() + margin, r.originZ() + r.sizeZ() + margin);
			for (Entity e : level.getEntities((Entity) null, box, RegionStreamer::shownAsMob)) {
				if (!seen.add(e)) {
					continue;
				}
				alive.add(e.getUUID());
				out.add(mobInfo(e));
			}
		}
		if (looks != null) {
			looks.retain(alive);
		}
		return out;
	}

	private static boolean shownAsMob(Entity e) {
		if (e instanceof net.minecraft.world.entity.player.Player || e.isRemoved() || e.isInvisible()) {
			return false;
		}
		return e instanceof net.minecraft.world.entity.LivingEntity || e instanceof net.minecraft.world.entity.item.ItemEntity
				|| e instanceof net.minecraft.world.entity.vehicle.boat.AbstractBoat
				|| e instanceof net.minecraft.world.entity.vehicle.minecart.AbstractMinecart;
	}

	private Protocol.MobInfo mobInfo(Entity e) {
		String type = BuiltInRegistries.ENTITY_TYPE.getKey(e.getType()).toString();
		float yaw = e.getYRot(), headYaw = e.getYHeadRot();
		if (e instanceof net.minecraft.world.entity.LivingEntity living) {
			yaw = living.yBodyRot;
		}
		String block = null, item = null;
		if (e instanceof net.minecraft.world.entity.item.ItemEntity drop) {
			ItemStack stack = drop.getItem();
			if (stack.getItem() instanceof BlockItem bi) {
				block = BlockStateParser.serialize(bi.getBlock().defaultBlockState());
			} else {
				com.mcartable.textures.TextureLibrary library = streamServer.textures();
				item = library == null ? null : library.itemTexture(BuiltInRegistries.ITEM.getKey(stack.getItem()).toString());
			}
		}
		com.mcartable.entities.EntityLooks.Look look = looks == null || e instanceof net.minecraft.world.entity.item.ItemEntity
				? null : looks.lookOf(e);
		return new Protocol.MobInfo(e.getUUID().toString(), type, e.getX(), e.getY(), e.getZ(), yaw, headYaw, e.getXRot(),
				e.getBbWidth(), e.getBbHeight(), look == null ? null : look.key(), look == null ? 1f : look.scale(), block, item);
	}

	/**
	 * Players (not spectators or invisible ones) in the streamed level; the stream server picks those near
	 * each viewer's area, plus the one it follows wherever they are.
	 */
	private List<Protocol.PlayerInfo> visiblePlayers() {
		List<Protocol.PlayerInfo> out = new ArrayList<>();
		if (watched.isEmpty()) {
			return out;
		}
		for (ServerPlayer p : level.players()) {
			if (p.isSpectator() || p.isInvisible()) {
				continue;
			}
			out.add(new Protocol.PlayerInfo(p.getUUID().toString(), p.getGameProfile().name(), p.getX(), p.getY(), p.getZ(),
					p.yBodyRot, p.getYHeadRot(), p.getXRot(), p.isCrouching(), skinLook(p)));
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
		ServerLevel before = level;
		refreshRegion();
		pending.clear();
		if (level != before) {
			setTickets(Set.of()); // the tickets were in the old dimension
		}
		streamServer.setRegionLimits(limits());
		streamServer.resendFullState();
	}

	/**
	 * Makes settings changed in game take effect without a restart (the config already holds the new
	 * values). Server thread.
	 */
	public void applySettings(java.util.Set<com.mcartable.settings.Settings.Effect> effects) {
		for (com.mcartable.settings.Settings.Effect effect : effects) {
			switch (effect) {
				case PASSWORD -> streamServer.changeViewerToken(config.viewerToken);
				case AREA -> regionChanged();
				case LIMITS -> streamServer.setRegionLimits(limits());
				case HEAD -> {
					HeadManager old = heads;
					if (old != null) {
						old.removeAll();
					}
					heads = config.headEnabled ? new HeadManager(config.headPolicy(), config.headSkin, config.headYawOffset) : null;
				}
				case SKINS -> skins = createSkins();
				case NONE -> { }
			}
		}
	}

	private RegionLimits limits() {
		return new RegionLimits(Math.max(1, config.maxRegionWidth), Math.max(1, config.maxRegionHeight),
				level.getMinY(), level.getMaxY() + 1, RegionLimits.VIEWER_BUFFER);
	}

	/** Keeps the chunks under {@code chunks} loaded with viewer tickets, and lets the others go. Server thread. */
	private void setTickets(Set<Long> chunks) {
		if (viewerTicket == null) {
			return;
		}
		for (java.util.Iterator<Long> it = ticketed.iterator(); it.hasNext(); ) {
			long packed = it.next();
			if (!chunks.contains(packed)) {
				level.getChunkSource().removeTicketWithRadius(viewerTicket, new ChunkPos((int) (packed >> 32), (int) packed), TICKET_RADIUS);
				it.remove();
			}
		}
		for (long packed : chunks) {
			if (ticketed.add(packed)) {
				level.getChunkSource().addTicketWithRadius(viewerTicket, new ChunkPos((int) (packed >> 32), (int) packed), TICKET_RADIUS);
			}
		}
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

	/** Air where the chunk is not loaded yet: it is sent again once it loads (never loaded here on the spot). */
	@Override
	public String stateAt(int x, int y, int z) {
		int cx = x >> 4, cz = z >> 4;
		LevelChunk chunk = lastChunk;
		// snapshots read a section at a time, so the same chunk comes up 4096 times in a row
		if (chunk == null || chunk.getPos().x() != cx || chunk.getPos().z() != cz || chunk.getLevel() != level) {
			chunk = level.getChunkSource().getChunkNow(cx, cz);
			lastChunk = chunk;
		}
		if (chunk == null) {
			return "minecraft:air";
		}
		// a 64-block area is half a million blocks; naming each state once instead of per block keeps resends cheap
		return stateNames.computeIfAbsent(chunk.getBlockState(cursor.set(x, y, z)), BlockStateParser::serialize);
	}

	/** Server thread only. Block states are interned by the game, so identity works. */
	private final java.util.Map<BlockState, String> stateNames = new java.util.IdentityHashMap<>();
	private LevelChunk lastChunk;

	@Override
	public void watchedRegionsChanged(List<Region> regions) {
		watched = regions;
		Set<Long> chunks = new java.util.HashSet<>();
		regions.forEach(r -> chunks.addAll(r.chunks()));
		setTickets(chunks);
	}

	@Override
	public List<Protocol.CatalogTab> catalog() {
		return catalog;
	}

	/** Applies a viewer's break or place after checking it. Server thread. */
	@Override
	public String applyEdit(Protocol.Edit edit, Region region) {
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
			return placeLikeTheGame(edit.placement(), pos, item, state, region);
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
	private String placeLikeTheGame(Protocol.Placement placement, BlockPos pos, BlockItem item, BlockState state, Region region) {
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
