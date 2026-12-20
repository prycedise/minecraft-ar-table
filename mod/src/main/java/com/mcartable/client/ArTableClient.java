package com.mcartable.client;

import com.mojang.blaze3d.platform.InputConstants;
import net.fabricmc.api.ClientModInitializer;
import net.fabricmc.fabric.api.client.event.lifecycle.v1.ClientTickEvents;
import net.fabricmc.fabric.api.client.keymapping.v1.KeyMappingHelper;
import net.minecraft.client.KeyMapping;
import net.minecraft.resources.Identifier;

/** Client side: a key (K by default, changeable in Controls) that opens the AR Table settings screen. */
public class ArTableClient implements ClientModInitializer {
	/** GLFW's code for the K key. */
	private static final int KEY_K = 75;

	@Override
	public void onInitializeClient() {
		KeyMapping.Category category = KeyMapping.Category.register(Identifier.fromNamespaceAndPath("artable", "main"));
		KeyMapping open = KeyMappingHelper.registerKeyMapping(
				new KeyMapping("key.artable.settings", InputConstants.Type.KEYBOARD, KEY_K, category));
		ClientTickEvents.END_CLIENT_TICK.register(client -> {
			while (open.consumeClick()) {
				if (client.gui.screen() == null) {
					client.setScreenAndShow(new SettingsScreen(null));
				}
			}
		});
	}
}
