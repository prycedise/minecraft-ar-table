package com.mcartable.client;

import com.mcartable.ArTableMod;
import com.mcartable.settings.Settings;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.components.AbstractWidget;
import net.minecraft.client.gui.components.Button;
import net.minecraft.client.gui.components.CycleButton;
import net.minecraft.client.gui.components.EditBox;
import net.minecraft.client.gui.components.Tooltip;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.client.server.IntegratedServer;
import net.minecraft.network.chat.Component;
import net.minecraft.server.level.ServerPlayer;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.TimeUnit;

/**
 * The AR Table settings in a screen, for the player whose game runs the server (single player, or the host
 * of a LAN world). Uses the same settings as {@code /artable set}; changes are applied on the server thread
 * when Done is pressed. On someone else's server it only points to the command.
 */
public final class SettingsScreen extends Screen {
	private static final int ROW = 22;
	private static final int FIELD_H = 20;
	private static final int WHITE = 0xFFFFFFFF;
	private static final int GREY = 0xFFA0A0A0;
	private static final int RED = 0xFFFF6060;

	private final Screen parent;
	private final Map<String, String> initial = new LinkedHashMap<>();
	private final Map<String, EditBox> boxes = new LinkedHashMap<>();
	private final Map<String, CycleButton<Boolean>> flags = new LinkedHashMap<>();
	private final List<Label> labels = new ArrayList<>();
	private String message = "";
	private int messageColour = GREY;
	private boolean local;

	private record Label(String text, int x, int y, int colour) {}

	public SettingsScreen(Screen parent) {
		super(Component.literal("AR Table settings"));
		this.parent = parent;
	}

	@Override
	protected void init() {
		boxes.clear();
		flags.clear();
		labels.clear();
		IntegratedServer server = minecraft.getSingleplayerServer();
		ArTableMod mod = ArTableMod.instance();
		local = server != null && mod != null;
		if (!local) {
			addRenderableWidget(Button.builder(Component.literal("Done"), b -> onClose())
					.bounds(width / 2 - 100, height - 30, 200, FIELD_H).build());
			return;
		}
		if (initial.isEmpty()) {
			Map<String, String> values = onServer(mod::values);
			if (values != null) {
				initial.putAll(values);
			}
		}

		int colW = Math.min(200, (width - 30) / 2);
		int left = width / 2 - colW - 5, right = width / 2 + 5;
		int top = 32;

		// left: password and the default area
		int y = top;
		labels.add(new Label("Viewer password (empty: watch only)", left, y, WHITE));
		y += 11;
		textBox(Settings.PASSWORD, left, y, colW, 64, "no password");
		y += ROW + 6;
		labels.add(new Label("Default area: corner X, Y, Z", left, y, WHITE));
		y += 11;
		int third = (colW - 8) / 3;
		textBox("originX", left, y, third, 9, "x");
		textBox("originY", left + third + 4, y, third, 9, "y");
		textBox("originZ", left + 2 * (third + 4), y, third, 9, "z");
		y += ROW + 2;
		labels.add(new Label("Size: width, height, depth", left, y, WHITE));
		y += 11;
		textBox("sizeX", left, y, third, 4, "x");
		textBox("sizeY", left + third + 4, y, third, 4, "y");
		textBox("sizeZ", left + 2 * (third + 4), y, third, 4, "z");
		y += ROW + 2;
		Button centre = Button.builder(Component.literal("Centre the area on me"), b -> centreOnMe())
				.bounds(left, y, colW, FIELD_H).build();
		centre.setTooltip(Tooltip.create(Component.literal("Moves the default area so you stand in its middle, its floor a quarter of its height below your feet. Applied at once.")));
		addRenderableWidget(centre);

		// right: features and limits
		y = top;
		labels.add(new Label("Features", right, y, WHITE));
		y += 11;
		for (String key : List.of("headEnabled", "playersEnabled", "mobsEnabled", "playerSkins")) {
			flag(key, right, y, colW);
			y += ROW;
		}
		labels.add(new Label("Default head skin (player name)", right, y + 2, GREY));
		y += 13;
		textBox("headSkin", right, y, colW, 16, "plain head");
		y += ROW + 6;
		labels.add(new Label("Limits: widest and tallest area, most mobs", right, y, WHITE));
		y += 11;
		textBox("maxRegionWidth", right, y, third, 4, "width");
		textBox("maxRegionHeight", right + third + 4, y, third, 4, "height");
		textBox("maxMobs", right + 2 * (third + 4), y, third, 5, "mobs");

		addRenderableWidget(Button.builder(Component.literal("Cancel"), b -> onClose())
				.bounds(width / 2 - 154, height - 28, 150, FIELD_H).build());
		addRenderableWidget(Button.builder(Component.literal("Done"), b -> save())
				.bounds(width / 2 + 4, height - 28, 150, FIELD_H).build());
	}

	private void textBox(String key, int x, int y, int w, int maxLength, String hint) {
		Settings.Setting s = Settings.find(key);
		EditBox box = new EditBox(font, x, y, w, FIELD_H, Component.literal(s.label()));
		box.setMaxLength(maxLength);
		box.setValue(initial.getOrDefault(key, ""));
		box.setHint(Component.literal(hint));
		tooltip(box, s);
		boxes.put(key, addRenderableWidget(box));
	}

	private void flag(String key, int x, int y, int w) {
		Settings.Setting s = Settings.find(key);
		CycleButton<Boolean> button = CycleButton.onOffBuilder(Boolean.parseBoolean(initial.getOrDefault(key, "true")))
				.create(x, y, w, FIELD_H, Component.literal(s.label()));
		tooltip(button, s);
		flags.put(key, addRenderableWidget(button));
	}

	private static void tooltip(AbstractWidget widget, Settings.Setting s) {
		String range = s.kind() == Settings.Kind.NUMBER ? " (" + s.min() + " to " + s.max() + ")" : "";
		widget.setTooltip(Tooltip.create(Component.literal(s.label() + range + "\nconfig: " + s.key())));
	}

	/** Applies every changed value on the server thread; stays open and shows what was refused, if anything. */
	private void save() {
		Map<String, String> changed = new LinkedHashMap<>();
		boxes.forEach((key, box) -> {
			if (!box.getValue().equals(initial.get(key))) {
				changed.put(key, box.getValue());
			}
		});
		flags.forEach((key, button) -> {
			String v = String.valueOf(button.getValue());
			if (!v.equals(initial.get(key))) {
				changed.put(key, v);
			}
		});
		if (changed.isEmpty()) {
			onClose();
			return;
		}
		ArTableMod mod = ArTableMod.instance();
		List<String> problems = onServer(() -> {
			List<String> out = new ArrayList<>();
			changed.forEach((key, value) -> {
				try {
					mod.change(key, value);
				} catch (IllegalArgumentException e) {
					out.add(e.getMessage());
				}
			});
			return out;
		});
		if (problems == null) {
			show("The server did not answer; nothing may have changed", RED);
		} else if (problems.isEmpty()) {
			onClose();
		} else {
			// what was accepted is saved; reload so the boxes show what the server holds now
			initial.clear();
			show(String.join("; ", problems), RED);
			rebuildWidgets();
		}
	}

	private void centreOnMe() {
		ArTableMod mod = ArTableMod.instance();
		IntegratedServer server = minecraft.getSingleplayerServer();
		if (minecraft.player == null || server == null) {
			return;
		}
		java.util.UUID id = minecraft.player.getUUID();
		String result = onServer(() -> {
			ServerPlayer p = server.getPlayerList().getPlayer(id);
			return p == null ? null : mod.centreAreaOn(p.level(), p.blockPosition()).toString();
		});
		if (result == null) {
			show("Could not find you on the server", RED);
			return;
		}
		for (String key : List.of("originX", "originY", "originZ")) {
			Map<String, String> values = onServer(mod::values);
			if (values != null) {
				initial.put(key, values.get(key));
				boxes.get(key).setValue(values.get(key));
			}
		}
		show("Default area is now " + result, GREY);
	}

	private void show(String text, int colour) {
		message = text;
		messageColour = colour;
	}

	/** Runs on the server thread and waits for it (briefly); null if it did not answer in time. */
	private <T> T onServer(java.util.function.Supplier<T> task) {
		IntegratedServer server = minecraft.getSingleplayerServer();
		if (server == null) {
			return null;
		}
		try {
			return server.submit(task).get(3, TimeUnit.SECONDS);
		} catch (Exception e) {
			ArTableMod.LOGGER.warn("AR Table settings: the server did not answer", e);
			return null;
		}
	}

	@Override
	public void extractRenderState(GuiGraphicsExtractor g) {
		super.extractRenderState(g);
		g.centeredText(font, title, width / 2, 12, WHITE);
		if (!local) {
			g.centeredText(font, "These settings belong to the server.", width / 2, height / 2 - 20, WHITE);
			g.centeredText(font, "An operator can change them there with /artable settings and /artable set.", width / 2, height / 2 - 6, GREY);
			return;
		}
		for (Label l : labels) {
			g.text(font, l.text(), l.x(), l.y(), l.colour());
		}
		if (!message.isEmpty()) {
			g.centeredText(font, message, width / 2, height - 42, messageColour);
		}
	}

	@Override
	public void onClose() {
		minecraft.setScreenAndShow(parent);
	}
}
