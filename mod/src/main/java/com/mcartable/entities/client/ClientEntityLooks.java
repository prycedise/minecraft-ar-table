package com.mcartable.entities.client;

import com.mcartable.entities.EntityLooks;
import com.mcartable.entities.EntityModel;
import com.mcartable.mixin.client.LivingEntityRendererInvoker;
import com.mcartable.mixin.client.ModelPartAccessor;
import com.mojang.blaze3d.vertex.PoseStack;
import net.minecraft.client.Minecraft;
import net.minecraft.client.model.geom.ModelPart;
import net.minecraft.client.model.geom.PartPose;
import net.minecraft.client.renderer.entity.AbstractBoatRenderer;
import net.minecraft.client.renderer.entity.AbstractMinecartRenderer;
import net.minecraft.client.renderer.entity.EntityRenderer;
import net.minecraft.client.renderer.entity.LivingEntityRenderer;
import net.minecraft.client.renderer.entity.state.EntityRenderState;
import net.minecraft.client.renderer.entity.state.LivingEntityRenderState;
import net.minecraft.resources.Identifier;
import net.minecraft.server.packs.resources.Resource;
import net.minecraft.world.entity.Entity;
import org.joml.Vector3f;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

import java.io.InputStream;
import java.lang.reflect.Field;
import java.lang.reflect.Modifier;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.IdentityHashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Takes entity models and textures from the game's own renderers, on the game's render thread (between
 * frames, so the player's own picture is never disturbed). The model is the one the game draws the entity
 * with, in its resting pose; the texture is the one for this entity (its variant: warm cow, tabby cat...).
 * Extra layers (sheep wool, armour, saddles) are not included. Only loaded where the client code exists.
 */
public final class ClientEntityLooks implements EntityLooks {
	private static final Logger LOGGER = LoggerFactory.getLogger("artable");
	/** How often an entity's look is checked again (it may grow up or change variant), in game ticks. */
	private static final long REFRESH_TICKS = 100;

	private record Known(Look look, long tick) {}

	private final Map<UUID, Known> known = new ConcurrentHashMap<>();
	private final Set<UUID> pending = ConcurrentHashMap.newKeySet();
	private final Map<String, Encoded> models = new ConcurrentHashMap<>();
	/** Render thread only: a number per model object, so keys stay short. */
	private final Map<ModelPart, Integer> modelIds = new IdentityHashMap<>();
	private final Set<String> failedTextures = ConcurrentHashMap.newKeySet();

	@Override
	public Look lookOf(Entity entity) {
		UUID id = entity.getUUID();
		long now = entity.level().getGameTime();
		Known k = known.get(id);
		if ((k == null || now - k.tick() >= REFRESH_TICKS) && pending.add(id)) {
			Minecraft.getInstance().execute(() -> {
				Look look = null;
				try {
					look = compute(entity);
				} catch (Throwable t) { // the renderers expect client entities; anything odd just means no model
					LOGGER.debug("No model for {}: {}", entity.getType(), t.toString());
				} finally {
					known.put(id, new Known(look, now));
					pending.remove(id);
				}
			});
		}
		return k == null ? null : k.look();
	}

	@Override
	public Encoded model(String key) {
		return models.get(key);
	}

	@Override
	public void retain(Set<UUID> alive) {
		known.keySet().retainAll(alive);
	}

	@SuppressWarnings({"rawtypes", "unchecked"})
	private Look compute(Entity entity) throws Exception {
		EntityRenderer renderer = Minecraft.getInstance().getEntityRenderDispatcher().getRenderer(entity);
		if (renderer instanceof LivingEntityRenderer living) {
			EntityRenderState state = renderer.createRenderState(entity, 1f);
			if (!(state instanceof LivingEntityRenderState ls)) {
				return null;
			}
			Identifier texture = living.getTextureLocation(ls);
			PoseStack pose = new PoseStack();
			((LivingEntityRendererInvoker) living).artable$scale(ls, pose);
			float scale = ls.scale * Math.abs(pose.last().pose().getScale(new Vector3f()).x);
			return look(living.getModel().root(), texture, EntityModel.Placement.LIVING, scale);
		}
		EntityModel.Placement placement;
		if (renderer instanceof AbstractBoatRenderer) {
			placement = new EntityModel.Placement(new float[] {0, 0.375f, 0}, 90, 0);
		} else if (renderer instanceof AbstractMinecartRenderer) {
			placement = new EntityModel.Placement(new float[] {0, 0.375f, 0}, 0, 0);
		} else {
			return null;
		}
		net.minecraft.client.model.EntityModel<?> model = findModel(renderer);
		Identifier texture = findTexture(renderer);
		return model == null || texture == null ? null : look(model.root(), texture, placement, 1f);
	}

	private Look look(ModelPart root, Identifier texture, EntityModel.Placement placement, float scale) throws Exception {
		int number = modelIds.computeIfAbsent(root, r -> modelIds.size() + 1);
		String key = number + "|" + texture;
		if (!models.containsKey(key)) {
			if (failedTextures.contains(texture.toString())) {
				return null;
			}
			Optional<Resource> resource = Minecraft.getInstance().getResourceManager().getResource(texture);
			if (resource.isEmpty()) {
				failedTextures.add(texture.toString());
				return null;
			}
			byte[] png;
			try (InputStream in = resource.get().open()) {
				png = in.readAllBytes();
			}
			Map<String, byte[]> crops = new HashMap<>();
			models.put(key, new Encoded(EntityModel.encode(convert("root", root), placement, texture.toString(), png, crops), crops));
		}
		return new Look(key, scale);
	}

	private static EntityModel.Part convert(String name, ModelPart part) {
		PartPose pose = part.getInitialPose();
		ModelPartAccessor access = (ModelPartAccessor) (Object) part;
		List<List<EntityModel.Quad>> cubes = new ArrayList<>();
		if (!part.skipDraw) {
			for (ModelPart.Cube cube : access.artable$cubes()) {
				List<EntityModel.Quad> faces = new ArrayList<>();
				for (ModelPart.Polygon polygon : cube.polygons) {
					ModelPart.Vertex[] v = polygon.vertices();
					if (v.length != 4) {
						continue;
					}
					float[] corners = new float[20];
					for (int i = 0; i < 4; i++) {
						corners[i * 5] = v[i].x();
						corners[i * 5 + 1] = v[i].y();
						corners[i * 5 + 2] = v[i].z();
						corners[i * 5 + 3] = v[i].u();
						corners[i * 5 + 4] = v[i].v();
					}
					faces.add(new EntityModel.Quad(corners));
				}
				cubes.add(faces);
			}
		}
		List<EntityModel.Part> children = new ArrayList<>();
		for (Map.Entry<String, ModelPart> child : access.artable$children().entrySet()) {
			if (child.getValue().visible) {
				children.add(convert(child.getKey(), child.getValue()));
			}
		}
		return new EntityModel.Part(name, new float[] {pose.x(), pose.y(), pose.z()},
				new float[] {pose.xRot(), pose.yRot(), pose.zRot()},
				new float[] {pose.xScale(), pose.yScale(), pose.zScale()}, cubes, children);
	}

	/** The first entity model a renderer holds (boats and minecarts keep it in a field). */
	private static net.minecraft.client.model.EntityModel<?> findModel(Object renderer) throws IllegalAccessException {
		for (Class<?> c = renderer.getClass(); c != null && c != Object.class; c = c.getSuperclass()) {
			for (Field f : c.getDeclaredFields()) {
				if (!Modifier.isStatic(f.getModifiers()) && net.minecraft.client.model.EntityModel.class.isAssignableFrom(f.getType())) {
					f.setAccessible(true);
					Object value = f.get(renderer);
					if (value != null) {
						return (net.minecraft.client.model.EntityModel<?>) value;
					}
				}
			}
		}
		return null;
	}

	/** The entity texture a renderer holds in a field (a boat's wood, the minecart's iron). */
	private static Identifier findTexture(Object renderer) throws IllegalAccessException {
		for (Class<?> c = renderer.getClass(); c != null && c != Object.class; c = c.getSuperclass()) {
			for (Field f : c.getDeclaredFields()) {
				if (f.getType() == Identifier.class) {
					f.setAccessible(true);
					Object value = f.get(Modifier.isStatic(f.getModifiers()) ? null : renderer);
					if (value instanceof Identifier id && id.getPath().startsWith("textures/entity/")) {
						return id;
					}
				}
			}
		}
		return null;
	}
}
