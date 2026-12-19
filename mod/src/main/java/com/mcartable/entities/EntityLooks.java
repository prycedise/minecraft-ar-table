package com.mcartable.entities;

import com.google.gson.JsonObject;
import net.minecraft.world.entity.Entity;

import java.util.Map;

/**
 * Real models and textures for entities, where the game's client code is there to read them from (single
 * player, or a server started from the game). Without it, viewers draw a box the size of each entity.
 */
public interface EntityLooks {
	/** Which model an entity uses and how much it is scaled. */
	record Look(String key, float scale) {}

	/** A model as sent to viewers and the cut-out textures it uses. */
	record Encoded(JsonObject model, Map<String, byte[]> textures) {}

	/**
	 * The entity's look, or null if it is not known yet; it is worked out in the background and comes with a
	 * later call. Server thread.
	 */
	Look lookOf(Entity entity);

	/** The model for a key from {@link #lookOf}, or null. Any thread. */
	Encoded model(String key);

	/** Forgets entities that are gone. Server thread. */
	default void retain(java.util.Set<java.util.UUID> alive) {}
}
