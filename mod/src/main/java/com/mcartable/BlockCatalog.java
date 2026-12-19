package com.mcartable;

import com.mcartable.protocol.Protocol;
import net.minecraft.commands.arguments.blocks.BlockStateParser;
import net.minecraft.server.MinecraftServer;
import net.minecraft.world.item.BlockItem;
import net.minecraft.world.item.CreativeModeTab;
import net.minecraft.world.item.CreativeModeTabs;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.level.block.Block;
import net.minecraft.world.level.block.Blocks;

import java.util.ArrayList;
import java.util.Collection;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/**
 * The viewer's creative inventory: the game's own creative tabs, keeping only items that place a block,
 * in the game's order. Blocks in {@code editDeniedBlocks} are left out, as are operator-only tabs.
 */
final class BlockCatalog {
	private BlockCatalog() {}

	/**
	 * Builds the catalog. Call once on the server thread when the server has started: rebuilding the tab
	 * contents is shared, static game state, and on a single-player server the client builds the same tabs
	 * when its creative inventory opens.
	 */
	static List<Protocol.CatalogTab> build(MinecraftServer server, Collection<String> denied) {
		try {
			CreativeModeTabs.tryRebuildTabContents(server.getWorldData().enabledFeatures(), false, server.registryAccess());
		} catch (RuntimeException e) {
			ArTableMod.LOGGER.warn("Could not build the creative tabs; the viewer inventory will be empty", e);
			return List.of();
		}
		Set<String> deniedIds = new HashSet<>(denied);
		List<Protocol.CatalogTab> tabs = new ArrayList<>();
		for (CreativeModeTab tab : CreativeModeTabs.tabs()) {
			if (tab.getType() != CreativeModeTab.Type.CATEGORY) {
				continue;
			}
			Set<Block> seen = new HashSet<>();
			List<Protocol.CatalogEntry> blocks = new ArrayList<>();
			for (ItemStack stack : tab.getDisplayItems()) {
				if (!(stack.getItem() instanceof BlockItem item)) {
					continue;
				}
				Block block = item.getBlock();
				if (block == Blocks.AIR || !seen.add(block)) {
					continue;
				}
				String state = BlockStateParser.serialize(block.defaultBlockState());
				int bracket = state.indexOf('[');
				if (deniedIds.contains(bracket < 0 ? state : state.substring(0, bracket))) {
					continue;
				}
				blocks.add(new Protocol.CatalogEntry(state, block.getName().getString()));
			}
			if (!blocks.isEmpty()) {
				tabs.add(new Protocol.CatalogTab(tab.getDisplayName().getString(), List.copyOf(blocks)));
			}
		}
		int count = tabs.stream().mapToInt(t -> t.blocks().size()).sum();
		ArTableMod.LOGGER.info("Viewer inventory: {} blocks in {} tabs", count, tabs.size());
		return List.copyOf(tabs);
	}
}
