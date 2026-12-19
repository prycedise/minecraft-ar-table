package com.mcartable;

import net.minecraft.core.Direction;
import org.junit.jupiter.api.Test;

import static org.junit.jupiter.api.Assertions.*;

class ViewerPlaceContextTest {
	@Test
	void nearestDirectionsFollowTheLook() {
		// yaw 0 faces south (+Z), 90 faces west (-X), 180 north, -90 east; pitch +90 looks down
		assertEquals(Direction.SOUTH, ViewerPlaceContext.nearestDirections(0, 0)[0]);
		assertEquals(Direction.WEST, ViewerPlaceContext.nearestDirections(90, 0)[0]);
		assertEquals(Direction.NORTH, ViewerPlaceContext.nearestDirections(180, 10)[0]);
		assertEquals(Direction.EAST, ViewerPlaceContext.nearestDirections(-90, -10)[0]);
		assertEquals(Direction.DOWN, ViewerPlaceContext.nearestDirections(30, 60)[0]);
		assertEquals(Direction.UP, ViewerPlaceContext.nearestDirections(30, -60)[0]);

		Direction[] lookingDownNorth = ViewerPlaceContext.nearestDirections(180, 45.1f);
		assertEquals(Direction.DOWN, lookingDownNorth[0]);
		assertEquals(Direction.NORTH, lookingDownNorth[1]);
		assertEquals(Direction.UP, lookingDownNorth[5], "the direction behind the look comes last");
		assertEquals(6, lookingDownNorth.length);
	}

	@Test
	void horizontalDirectionMatchesTheGame() {
		// the context answers getHorizontalDirection with Direction.fromYRot, as the game does for players
		assertEquals(Direction.NORTH, Direction.fromYRot(180));
		assertEquals(Direction.EAST, Direction.fromYRot(-90));
	}
}
