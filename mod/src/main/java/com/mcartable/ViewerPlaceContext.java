package com.mcartable;

import net.minecraft.core.Direction;
import net.minecraft.world.InteractionHand;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.context.BlockPlaceContext;
import net.minecraft.world.level.Level;
import net.minecraft.world.phys.BlockHitResult;

import java.util.Arrays;
import java.util.Comparator;

/**
 * A block placement by a viewer, who is not a player: the game's placement code asks the context which
 * way the "player" looks, so this answers from the viewer's pointing direction instead. With it, stairs,
 * logs, slabs, furnaces, torches, doors and so on are placed exactly as the game would place them.
 */
final class ViewerPlaceContext extends BlockPlaceContext {
	private final float yaw;
	private final float pitch;
	private final Direction[] nearest;

	ViewerPlaceContext(Level level, ItemStack stack, BlockHitResult hit, float yaw, float pitch) {
		super(level, null, InteractionHand.MAIN_HAND, stack, hit);
		this.yaw = yaw;
		this.pitch = pitch;
		this.nearest = nearestDirections(yaw, pitch);
	}

	/** The six directions, closest to the look direction first (what the game gets from the player). */
	static Direction[] nearestDirections(float yaw, float pitch) {
		double y = Math.toRadians(yaw), p = Math.toRadians(pitch);
		// Minecraft's look vector
		double lx = -Math.sin(y) * Math.cos(p), ly = -Math.sin(p), lz = Math.cos(y) * Math.cos(p);
		Direction[] all = Direction.values().clone();
		Arrays.sort(all, Comparator.comparingDouble(d -> -(d.getStepX() * lx + d.getStepY() * ly + d.getStepZ() * lz)));
		return all;
	}

	@Override
	public Direction getHorizontalDirection() {
		return Direction.fromYRot(yaw);
	}

	@Override
	public float getRotation() {
		return yaw;
	}

	@Override
	public boolean isSecondaryUseActive() {
		return false; // not sneaking
	}

	@Override
	public Direction getNearestLookingDirection() {
		return nearest[0];
	}

	@Override
	public Direction getNearestLookingVerticalDirection() {
		return pitch < 0 ? Direction.UP : Direction.DOWN;
	}

	@Override
	public Direction[] getNearestLookingDirections() {
		return nearest.clone();
	}
}
