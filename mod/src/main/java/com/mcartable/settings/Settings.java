package com.mcartable.settings;

import com.mcartable.ArTableConfig;
import com.mcartable.region.Region;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.function.BiConsumer;
import java.util.function.Function;
import java.util.regex.Pattern;

/**
 * The settings that can be changed while the game runs, from the {@code /artable} command or the settings
 * screen: what each one is, how it is checked, and what has to happen afterwards. Keys are the names in
 * {@code config/artable.json}. No game classes, so it can be tested.
 */
public final class Settings {
	private Settings() {}

	/** What a change needs so that it takes effect straight away. */
	public enum Effect {
		/** Read when used (players, mobs, how many mobs). */
		NONE,
		/** Connected viewers are checked against the new password. */
		PASSWORD,
		/** The default area moved or changed size: viewers on it get it again. */
		AREA,
		/** The limits for viewers' own areas. */
		LIMITS,
		/** The floating heads are made again. */
		HEAD,
		/** Player skins on or off. */
		SKINS,
	}

	public enum Kind { TEXT, FLAG, NUMBER }

	/** One setting: its key, kind, group and label for the screen, number range, and effect. */
	public record Setting(String key, Kind kind, String group, String label, int min, int max, Effect effect,
			Function<ArTableConfig, String> getter, BiConsumer<ArTableConfig, String> setter) {
		/** The current value, with the password hidden. */
		public String shown(ArTableConfig c) {
			String v = getter.apply(c);
			if (key.equals(PASSWORD)) {
				return v.isEmpty() ? "(none: editing is off)" : "(set, " + v.length() + " characters)";
			}
			return v;
		}
	}

	public static final String PASSWORD = "viewerToken";
	private static final Pattern PLAYER_NAME = Pattern.compile("[A-Za-z0-9_]{0,16}");
	private static final int MAX_PASSWORD = 64;
	private static final int WORLD_LIMIT = 30_000_000;

	public static final List<Setting> ALL = List.of(
			text(PASSWORD, "Password", "Viewer password (empty: watch only)", Effect.PASSWORD,
					c -> c.viewerToken, (c, v) -> c.viewerToken = v),
			number("originX", "Default area", "Corner X", -WORLD_LIMIT, WORLD_LIMIT, Effect.AREA, c -> c.originX, (c, v) -> c.originX = v),
			number("originY", "Default area", "Corner Y", -2048, 2048, Effect.AREA, c -> c.originY, (c, v) -> c.originY = v),
			number("originZ", "Default area", "Corner Z", -WORLD_LIMIT, WORLD_LIMIT, Effect.AREA, c -> c.originZ, (c, v) -> c.originZ = v),
			number("sizeX", "Default area", "Width (x)", 1, 256, Effect.AREA, c -> c.sizeX, (c, v) -> c.sizeX = v),
			number("sizeY", "Default area", "Height (y)", 1, 256, Effect.AREA, c -> c.sizeY, (c, v) -> c.sizeY = v),
			number("sizeZ", "Default area", "Depth (z)", 1, 256, Effect.AREA, c -> c.sizeZ, (c, v) -> c.sizeZ = v),
			flag("headEnabled", "Features", "Floating head", Effect.HEAD, c -> c.headEnabled, (c, v) -> c.headEnabled = v),
			text("headSkin", "Features", "Default head skin (player name)", Effect.HEAD, c -> c.headSkin, (c, v) -> c.headSkin = v),
			flag("playersEnabled", "Features", "Players on the table", Effect.NONE, c -> c.playersEnabled, (c, v) -> c.playersEnabled = v),
			flag("mobsEnabled", "Features", "Mobs on the table", Effect.NONE, c -> c.mobsEnabled, (c, v) -> c.mobsEnabled = v),
			flag("playerSkins", "Features", "Player skins", Effect.SKINS, c -> c.playerSkins, (c, v) -> c.playerSkins = v),
			number("maxRegionWidth", "Limits", "Widest area a viewer may pick", 16, 256, Effect.LIMITS,
					c -> c.maxRegionWidth, (c, v) -> c.maxRegionWidth = v),
			number("maxRegionHeight", "Limits", "Tallest area a viewer may pick", 16, 384, Effect.LIMITS,
					c -> c.maxRegionHeight, (c, v) -> c.maxRegionHeight = v),
			number("maxMobs", "Limits", "Most mobs sent to each viewer", 0, 1024, Effect.NONE, c -> c.maxMobs, (c, v) -> c.maxMobs = v));

	/** The setting with this key (any case), or null. */
	public static Setting find(String key) {
		for (Setting s : ALL) {
			if (s.key().equalsIgnoreCase(key)) {
				return s;
			}
		}
		return null;
	}

	/** The keys, for command suggestions. */
	public static List<String> keys() {
		List<String> out = new ArrayList<>();
		for (Setting s : ALL) {
			out.add(s.key());
		}
		return out;
	}

	/**
	 * Checks {@code raw} and stores it. Returns the value as stored; throws {@link IllegalArgumentException}
	 * with a message for the player if it is not allowed, leaving the config as it was.
	 */
	public static String set(ArTableConfig config, Setting setting, String raw) {
		String value = raw == null ? "" : raw.trim();
		switch (setting.kind()) {
			case FLAG -> value = String.valueOf(parseFlag(value));
			case NUMBER -> {
				int n;
				try {
					n = Integer.parseInt(value);
				} catch (NumberFormatException e) {
					throw new IllegalArgumentException(setting.label() + " must be a whole number");
				}
				if (n < setting.min() || n > setting.max()) {
					throw new IllegalArgumentException(setting.label() + " must be from " + setting.min() + " to " + setting.max());
				}
				value = String.valueOf(n);
			}
			case TEXT -> {
				if (setting.key().equals(PASSWORD) && (value.length() > MAX_PASSWORD || value.chars().anyMatch(ch -> ch < 32))) {
					throw new IllegalArgumentException("The password can have at most " + MAX_PASSWORD + " characters");
				}
				if (setting.key().equals("headSkin") && !PLAYER_NAME.matcher(value).matches()) {
					throw new IllegalArgumentException("Not a player name: up to 16 letters, digits or _");
				}
			}
		}
		String before = setting.getter().apply(config);
		setting.setter().accept(config, value);
		if (setting.effect() == Effect.AREA) {
			try {
				config.region();
			} catch (IllegalArgumentException e) {
				setting.setter().accept(config, before);
				throw new IllegalArgumentException("That area is not allowed: " + e.getMessage());
			}
		}
		return value;
	}

	/**
	 * Sets the default area to {@code sizeX} by {@code sizeZ} centred on a block position, its floor a quarter
	 * of its height below it, so the player stands in it with the ground underneath showing.
	 */
	public static Region centreOn(ArTableConfig config, int x, int y, int z) {
		config.originX = x - config.sizeX / 2;
		config.originY = y - config.sizeY / 4;
		config.originZ = z - config.sizeZ / 2;
		return config.region();
	}

	static boolean parseFlag(String value) {
		return switch (value.toLowerCase(Locale.ROOT)) {
			case "true", "on", "yes", "1" -> true;
			case "false", "off", "no", "0" -> false;
			default -> throw new IllegalArgumentException("Use on or off");
		};
	}

	private static Setting text(String key, String group, String label, Effect effect,
			Function<ArTableConfig, String> get, BiConsumer<ArTableConfig, String> set) {
		return new Setting(key, Kind.TEXT, group, label, 0, 0, effect, c -> {
			String v = get.apply(c);
			return v == null ? "" : v;
		}, set);
	}

	private static Setting flag(String key, String group, String label, Effect effect,
			Function<ArTableConfig, Boolean> get, BiConsumer<ArTableConfig, Boolean> set) {
		return new Setting(key, Kind.FLAG, group, label, 0, 1, effect, c -> String.valueOf(get.apply(c)),
				(c, v) -> set.accept(c, Boolean.parseBoolean(v)));
	}

	private static Setting number(String key, String group, String label, int min, int max, Effect effect,
			Function<ArTableConfig, Integer> get, BiConsumer<ArTableConfig, Integer> set) {
		return new Setting(key, Kind.NUMBER, group, label, min, max, effect, c -> String.valueOf(get.apply(c)),
				(c, v) -> set.accept(c, Integer.parseInt(v)));
	}
}
