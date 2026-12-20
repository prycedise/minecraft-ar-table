package com.mcartable.head;

import com.mcartable.protocol.Protocol;
import com.mcartable.protocol.ProtocolException;
import com.mojang.serialization.JsonOps;
import net.minecraft.world.item.component.ResolvableProfile;
import org.junit.jupiter.api.Test;

import java.nio.charset.StandardCharsets;
import java.util.Base64;

import static org.junit.jupiter.api.Assertions.*;

class HeadStylesTest {
	@Test
	void everyStyleIsAProfileTheGameUnderstands() {
		for (String style : Protocol.HEAD_STYLES) {
			var json = HeadStyles.profile(style);
			assertNotNull(json, style);
			var parsed = ResolvableProfile.CODEC.parse(JsonOps.INSTANCE, json);
			assertTrue(parsed.result().isPresent(), style + ": " + parsed.error().map(Object::toString).orElse(""));
		}
		assertNull(HeadStyles.profile("creeper"));
		assertNull(HeadStyles.profile(null));
	}

	@Test
	void texturesComeFromMojang() {
		String value = HeadStyles.profile("camera").getAsJsonArray("properties").get(0).getAsJsonObject().get("value").getAsString();
		String json = new String(Base64.getDecoder().decode(value), StandardCharsets.UTF_8);
		assertTrue(json.contains("http://textures.minecraft.net/texture/e5d31ec587fe5a08443785a4dc53dfeaf95ad966532680b5841fdbd62a250c83"));
		ResolvableProfile alex = ResolvableProfile.CODEC.parse(JsonOps.INSTANCE, HeadStyles.profile("alex")).getOrThrow();
		assertEquals("minecraft:entity/player/slim/alex", alex.skinPatch().body().orElseThrow().id().toString());
	}

	@Test
	void headMessageRoundTrip() throws Exception {
		assertEquals("headset", Protocol.parseHead(Protocol.parse(Protocol.head("headset"))));
		assertNull(Protocol.parseHead(Protocol.parse(Protocol.head(null))));
		assertThrows(ProtocolException.class, () -> Protocol.parseHead(Protocol.parse("{\"type\":\"head\",\"style\":\"creeper\"}")));
	}
}
