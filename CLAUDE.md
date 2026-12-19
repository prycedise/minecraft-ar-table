# Minecraft AR Table: Project Notes

## Goal
Show a small, live region of a Minecraft Java Edition world as a miniature on a real table, using AR. A Fabric mod streams the world to a Unity app. Heavy work happens on the PC. The AR device only renders and sends input.

First target: Meta Quest 2 (passthrough mixed reality through Unity OpenXR: Meta), chosen after the available phone turned out not to be ARCore-certified. An Android phone (ARCore) layer also exists. Later target: HoloLens 1 (gaze/air-tap, weak hardware). Keep the AR layer swappable.

## Repo layout
```
/mod      Fabric mod (Java), server-side logic and WebSocket server
/viewer   Unity 6 project (C#), AR Foundation, mesh rendering, input
/docs     Protocol spec and notes
```

## Versions
- Minecraft: latest stable Java Edition release. Do not support older versions.
- Check fabricmc.net/develop for the current Minecraft, Fabric Loader, Fabric API and Loom versions before scaffolding. Do not rely on memory for version numbers or mappings.
- Java: whatever JDK the latest Minecraft requires (21 or newer).
- Unity: Unity 6 with Android Build Support and AR Foundation/ARCore.

## Architecture
1. **Mod (server-side)** watches a configurable cuboid region (start 32x32x32), reads blocks, and sends them to connected viewers over WebSocket. It applies block edits from viewers.
2. **Viewer (Unity)** receives block data, builds greedy-meshed geometry per chunk section, and renders it scaled down and anchored to a detected table plane.
3. **Head entity:** the viewer's device is not a normal player. The mod spawns a floating head entity (non-player, e.g. an invisible armor stand wearing a player head, or a custom entity) and updates its pose from the device each tick. Other players see a giant head hovering over the build.

## Coordinate mapping
The table is a miniature, so the viewer is effectively a giant.
```
worldPos = regionOrigin + (devicePos - tableAnchor) / scale
```
`scale` is configurable (start around 1:50, meaning 1 world block = 2 cm). The inverse mapping places other players as tiny figures on the table. Rotation passes through unchanged.

## Protocol (WebSocket, v0)
Start with JSON text frames for everything. Move chunk payloads to binary later if bandwidth requires it. Every message has a `type` and the connection starts with a `hello` carrying a protocol version.

Server to viewer:
- `region_info`: origin, size, block palette version
- `section_snapshot`: section position, palette (block state strings), indices (run-length encoded)
- `block_update`: list of {x, y, z, state}
- `entities`: other players' positions, in world coordinates

Viewer to server:
- `hello`: protocol version, client name
- `pose`: device position and rotation in world coordinates (already mapped), sent at about 20 Hz
- `edit`: {action: "break" | "place", x, y, z, state}

The server validates edits (inside the region, permitted block) before applying them.

## Rendering notes (viewer)
- Greedy meshing per 16x16x16 section. Rebuild only sections touched by an update.
- Keep draw calls and triangle counts low. HoloLens 1 is the eventual target.
- Skip faces hidden between solid blocks. One texture atlas, one material.
- Put all AR/platform specifics (plane detection, anchoring, tap input) behind a thin interface, e.g. `IPlatformLayer`, so Android and HoloLens implementations can be swapped. Meshing and networking must not depend on AR classes.

## Milestones
1. Fabric mod scaffolds and runs. Logs blocks in a region.
2. WebSocket server in the mod. A test client (script) receives snapshots and updates.
3. Unity desktop viewer renders the streamed region in the editor, with no AR yet.
4. Android AR: anchor the miniature to a table plane.
5. Pose upload and the floating head entity.
6. Tap to break and place blocks.
7. Multiplayer polish: other players shown on the table, performance tuning.
8. Optional: HoloLens 1 port.

## Working agreements
- The human can run Minecraft, the Unity editor, and the phone. Claude Code builds the mod with Gradle, runs tests, and fixes compiler errors itself.
- Keep `/docs/protocol.md` in sync with the code whenever messages change.
- Write unit tests for meshing and for protocol encode/decode. They are the most testable parts.
- Make small, commit-sized changes. Prefer working increments over big rewrites.
- When unsure about a Fabric, Minecraft, or Unity API, read the current docs or source instead of guessing.
