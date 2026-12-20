package com.mcartable.head;

import com.mcartable.ArTableMod;
import com.mcartable.mixin.DisplayAccessor;
import com.mcartable.mixin.ItemDisplayAccessor;
import com.mcartable.net.StreamServer;
import com.mcartable.protocol.Protocol;
import com.mcartable.region.Region;
import com.mojang.math.Transformation;
import net.minecraft.core.BlockPos;
import net.minecraft.core.component.DataComponents;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.world.entity.Display;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.entity.EntityTypes;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.Items;
import net.minecraft.world.item.component.ResolvableProfile;
import org.joml.Quaternionf;
import org.joml.Vector3f;

import java.util.HashMap;
import java.util.HashSet;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * One floating player head per viewer, at the pose its device sends. The head is an item display entity:
 * vanilla (every client sees it without the mod), no hitbox or physics, any size, and it glides between
 * updates. Runs on the server thread.
 */
public final class HeadManager {
	/** Marks our heads, so ones left in a saved world (e.g. after a crash) are not loaded again. */
	public static final String TAG = "artable_head";
	/** Item display draws a player head half a block wide at scale 1. */
	private static final double HEAD_ITEM_SIZE = 0.5;
	/** Ticks the client spends gliding to each new pose; poses arrive about once per tick. */
	private static final int GLIDE_TICKS = 2;

	private final HeadPolicy policy;
	private final String skin;
	private final float yawOffset;
	private final Map<Integer, Head> heads = new HashMap<>();
	/** The head being added right now, so the entity load check sees it as ours. */
	private Entity spawning;

	private static final class Head {
		final Display.ItemDisplay entity;
		double size;
		/** The style the head wears (null: the server's default). */
		String style;

		Head(Display.ItemDisplay entity) {
			this.entity = entity;
		}
	}

	public HeadManager(HeadPolicy policy, String skin, float yawOffset) {
		this.policy = policy;
		this.skin = skin == null ? "" : skin.trim();
		this.yawOffset = yawOffset;
	}

	/** Moves, adds and removes heads to match the viewers' latest poses. Call once per tick. */
	public void tick(ServerLevel level, List<StreamServer.ViewerPose> poses) {
		Set<Integer> shown = new HashSet<>();
		for (StreamServer.ViewerPose vp : poses) {
			Protocol.Pose pose = vp.pose();
			if (!policy.accepts(vp.region(), pose, vp.ageMillis())
					|| !level.isLoaded(BlockPos.containing(pose.x(), pose.y(), pose.z()))) {
				continue;
			}
			Head head = heads.get(vp.id());
			if (head != null && (head.entity.isRemoved() || head.entity.level() != level)) {
				head.entity.discard();
				head = null;
			}
			if (head == null) {
				head = spawn(level, pose, vp.client(), vp.head());
				if (head == null) {
					continue;
				}
				heads.put(vp.id(), head);
			} else if (!java.util.Objects.equals(head.style, vp.head())) {
				head.style = vp.head();
				((ItemDisplayAccessor) head.entity).artable$setItemStack(headItem(head.style));
			}
			move(head, pose);
			shown.add(vp.id());
		}
		for (Iterator<Map.Entry<Integer, Head>> it = heads.entrySet().iterator(); it.hasNext(); ) {
			Map.Entry<Integer, Head> e = it.next();
			if (!shown.contains(e.getKey())) {
				e.getValue().entity.discard();
				it.remove();
			}
		}
	}

	/** Removes every head, e.g. when the server stops (before the world is saved). */
	public void removeAll() {
		heads.values().forEach(h -> h.entity.discard());
		heads.clear();
	}

	/** True for a head this manager did not spawn: one saved in the world by an earlier run. */
	public boolean isLeftover(Entity entity) {
		if (!entity.entityTags().contains(TAG) || entity == spawning) {
			return false;
		}
		for (Head h : heads.values()) {
			if (h.entity == entity) {
				return false;
			}
		}
		return true;
	}

	/**
	 * The player head for a style the viewer picked; with none, the config's {@code headSkin} player, or the
	 * plain head.
	 */
	private ItemStack headItem(String style) {
		ItemStack stack = new ItemStack(Items.PLAYER_HEAD);
		com.google.gson.JsonObject json = HeadStyles.profile(style);
		if (json != null) {
			ResolvableProfile profile = ResolvableProfile.CODEC.parse(com.mojang.serialization.JsonOps.INSTANCE, json)
					.resultOrPartial(e -> ArTableMod.LOGGER.warn("Head style '{}' not understood: {}", style, e)).orElse(null);
			if (profile != null) {
				stack.set(DataComponents.PROFILE, profile);
				return stack;
			}
		}
		if (!skin.isEmpty()) {
			stack.set(DataComponents.PROFILE, ResolvableProfile.createUnresolved(skin));
		}
		return stack;
	}

	private Head spawn(ServerLevel level, Protocol.Pose pose, String client, String style) {
		Display.ItemDisplay entity = new Display.ItemDisplay(EntityTypes.ITEM_DISPLAY, level);
		entity.addTag(TAG);
		float[] angles = HeadPolicy.displayAngles(pose.yaw(), pose.pitch(), yawOffset);
		entity.snapTo(pose.x(), pose.y(), pose.z(), angles[0], angles[1]);
		((ItemDisplayAccessor) entity).artable$setItemStack(headItem(style));
		DisplayAccessor display = (DisplayAccessor) entity;
		display.artable$setPosRotInterpolationDuration(GLIDE_TICKS);
		display.artable$setViewRange(4f); // a giant head should be visible from far away
		spawning = entity;
		boolean added;
		try {
			added = level.addFreshEntity(entity);
		} finally {
			spawning = null;
		}
		if (!added) {
			ArTableMod.LOGGER.warn("Could not spawn the floating head for viewer '{}'", client);
			return null;
		}
		ArTableMod.LOGGER.info("Floating head added for viewer '{}'", client);
		Head head = new Head(entity);
		head.style = style;
		return head;
	}

	private void move(Head head, Protocol.Pose pose) {
		Display.ItemDisplay entity = head.entity;
		float[] angles = HeadPolicy.displayAngles(pose.yaw(), pose.pitch(), yawOffset);
		entity.snapTo(pose.x(), pose.y(), pose.z(), angles[0], angles[1]);
		double size = policy.size(pose);
		if (Math.abs(size - head.size) > 0.05) {
			head.size = size;
			float s = (float) (size / HEAD_ITEM_SIZE);
			((DisplayAccessor) entity).artable$setTransformation(
					new Transformation(new Vector3f(), new Quaternionf(), new Vector3f(s, s, s), new Quaternionf()));
		}
	}
}
