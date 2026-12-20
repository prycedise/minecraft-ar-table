package com.mcartable.settings;

import com.mcartable.ArTableConfig;
import org.junit.jupiter.api.Test;

import java.util.HashSet;
import java.util.Set;

import static org.junit.jupiter.api.Assertions.*;

class SettingsTest {
	@Test
	void keysAreTheConfigNamesAndUnique() throws Exception {
		Set<String> seen = new HashSet<>();
		for (Settings.Setting s : Settings.ALL) {
			assertTrue(seen.add(s.key()), s.key());
			assertNotNull(ArTableConfig.class.getField(s.key()), s.key());
		}
		assertSame(Settings.find("viewerToken"), Settings.find("VIEWERTOKEN"));
		assertNull(Settings.find("port"), "the port needs a restart, so it is not offered");
	}

	@Test
	void valuesAreCheckedAndStored() {
		ArTableConfig c = new ArTableConfig();
		assertEquals("false", Settings.set(c, Settings.find("mobsEnabled"), "off"));
		assertFalse(c.mobsEnabled);
		assertEquals("true", Settings.set(c, Settings.find("mobsEnabled"), "ON"));
		assertEquals("200", Settings.set(c, Settings.find("maxMobs"), " 200 "));
		assertEquals(200, c.maxMobs);
		assertThrows(IllegalArgumentException.class, () -> Settings.set(c, Settings.find("maxMobs"), "5000"));
		assertThrows(IllegalArgumentException.class, () -> Settings.set(c, Settings.find("maxMobs"), "lots"));
		assertThrows(IllegalArgumentException.class, () -> Settings.set(c, Settings.find("headEnabled"), "maybe"));
		assertThrows(IllegalArgumentException.class, () -> Settings.set(c, Settings.find("headSkin"), "not a name!"));
		assertEquals(200, c.maxMobs, "a refused value leaves the old one");

		Settings.set(c, Settings.find("viewerToken"), "  1234 ");
		assertEquals("1234", c.viewerToken);
		assertEquals("(set, 4 characters)", Settings.find("viewerToken").shown(c));
		Settings.set(c, Settings.find("viewerToken"), "");
		assertTrue(Settings.find("viewerToken").shown(c).startsWith("(none"));
	}

	@Test
	void areaChangesKeepAValidArea() {
		ArTableConfig c = new ArTableConfig();
		Settings.set(c, Settings.find("sizeX"), "48");
		assertEquals(48, c.region().sizeX());
		assertThrows(IllegalArgumentException.class, () -> Settings.set(c, Settings.find("sizeY"), "0"));
		var r = Settings.centreOn(c, 100, 70, -20);
		assertEquals(100 - 24, r.originX());
		assertEquals(70 - 8, r.originY());
		assertEquals(-20 - 16, r.originZ());
	}
}
