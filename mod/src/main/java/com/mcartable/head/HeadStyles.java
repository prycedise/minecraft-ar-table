package com.mcartable.head;

import com.google.gson.JsonArray;
import com.google.gson.JsonObject;

import java.nio.charset.StandardCharsets;
import java.util.Base64;

/**
 * The looks a viewer can pick for its floating head, as the JSON of the player head's {@code profile}
 * component (parsed with the game's codec in {@link HeadManager}). Steve and Alex use the game's own default
 * skins (a texture override, so they show for every player without a download); the headset and camera are
 * custom head textures on Mojang's texture server. No game classes, so it can be tested.
 */
public final class HeadStyles {
	private HeadStyles() {}

	/** Steve wearing a VR headset. */
	static final String HEADSET_TEXTURE =
			"http://textures.minecraft.net/texture/815966d29c22fc91ecc0c0dadfd805d689c5714d475aa93e4b664ee59aca3bf8";
	/** A camera. */
	static final String CAMERA_TEXTURE =
			"http://textures.minecraft.net/texture/e5d31ec587fe5a08443785a4dc53dfeaf95ad966532680b5841fdbd62a250c83";

	/** The profile component for a style, or null for an unknown one. */
	public static JsonObject profile(String style) {
		if (style == null) {
			return null;
		}
		return switch (style) {
			case "steve" -> textureOverride("minecraft:entity/player/wide/steve");
			case "alex" -> textureOverride("minecraft:entity/player/slim/alex");
			case "headset" -> customTexture(HEADSET_TEXTURE);
			case "camera" -> customTexture(CAMERA_TEXTURE);
			default -> null;
		};
	}

	private static JsonObject textureOverride(String texture) {
		JsonObject o = new JsonObject();
		o.addProperty("texture", texture);
		return o;
	}

	/** A profile whose {@code textures} property names the skin, as heads with custom textures have. */
	private static JsonObject customTexture(String url) {
		String json = "{\"textures\":{\"SKIN\":{\"url\":\"" + url + "\"}}}";
		JsonObject property = new JsonObject();
		property.addProperty("name", "textures");
		property.addProperty("value", Base64.getEncoder().encodeToString(json.getBytes(StandardCharsets.UTF_8)));
		JsonArray properties = new JsonArray();
		properties.add(property);
		JsonObject o = new JsonObject();
		o.add("properties", properties);
		return o;
	}
}
