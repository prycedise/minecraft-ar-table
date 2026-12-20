# Minecraft AR Table: Project Notes

## Goal
Show a small, live region of a Minecraft Java Edition world as a miniature on a real table, using AR. A Fabric mod streams the world to a Unity app. Heavy work happens on the PC. The AR device only renders and sends input.

First target: Meta Quest 2 (passthrough mixed reality through Unity OpenXR: Meta, hand tracking, no controllers needed), chosen after the available phone turned out not to be ARCore-certified. An Android phone (ARCore) layer also exists. Keep the AR layer swappable so other headsets can be added later.

## Repo layout
```
/mod      Fabric mod (Java), server-side logic and WebSocket server
/viewer   Unity 6 project (C#), AR Foundation / OpenXR Meta, mesh rendering, input
/docs     Protocol spec (protocol.md) and notes
```

## Versions
- Minecraft: latest stable Java Edition release (currently 26.4.1, Mojang names). Do not support older versions.
- Check fabricmc.net/develop for the current Minecraft, Fabric Loader, Fabric API and Loom versions before upgrading. Do not rely on memory for version numbers or mappings; check signatures with `javap` against the mapped jar in the Loom cache.
- Java: whatever JDK the latest Minecraft requires (25 now).
- Unity: 6000.7.1f1, built-in render pipeline, Android Build Support, AR Foundation 6.7, OpenXR 1.18 with Meta OpenXR 2.7.

## Architecture
1. **Mod (server-side)** watches a configurable cuboid region (default 32x32x32), reads blocks, and sends them to connected viewers over WebSocket. It applies checked block edits from viewers and sends the nearby players, block textures/models and the inventory catalog.
2. **Viewer (Unity)** receives block data, builds greedy-meshed geometry per 16x16x16 section, and renders it scaled down and anchored to the table.
3. **Head entity:** the viewer's device is not a normal player. The mod shows one floating player head per viewer (an item display entity) at the device pose. Other players see a giant head hovering over the build. Each viewer picks its look with `head` (Steve, Alex, VR headset, camera; `HeadStyles` builds the profile JSON, parsed with the game's codec). Leftover heads in saved worlds are not loaded again.

## Coordinate mapping
The table is a miniature, so the viewer is effectively a giant.
```
worldPos = regionOrigin + (devicePos - tableAnchor) / scale
```
Mesh space is block units from the region origin with Z negated (Unity is left-handed): `mesh = (x - ox, y - oy, -(z - oz))`. `TableMapping` holds both directions; a Minecraft yaw becomes Unity yaw + 180 in mesh space. The default scale is about 1:50 (1 block = 2 cm), changed with a two-hand pinch.

## Protocol (WebSocket, v0)
JSON text frames, each with a `type`; the viewer starts with `hello`. Full spec: `docs/protocol.md` (keep it in sync with the code).

Server to viewer: `hello`, `region_info`, `section_snapshot` (palette + run-length indices), `block_update`, `block_textures` (PNGs plus per-state faces or model elements, sent before first use), `entities` (players near the region plus `mobs`, only when changed), `entity_models` (mob models and cut-out textures, before first use), `player_list` (every player, for following), `block_catalog` (inventory tabs, once per connection), `error`.

Viewer to server: `hello` (with optional `token`, the viewer password, and `region` to resume an area), `pose` (~20 Hz, already in world coordinates), `edit` (break/place), `head` (the floating head's look), `textures_request` (icon textures, at most 512 states), `region_request` (move or resize this viewer's own area; `keep` sends only changed sections), `follow` (always send this player).

The server validates edits: right password, inside the region, chunk loaded, not in `editDeniedBlocks`, target replaceable for place.

## What exists beyond the original plan
- **Block textures and shapes at runtime:** the mod reads blockstate/model JSON and PNGs from the player's own game files (the client jar on the classpath, the launcher's version jar, or packs in `textureSources`) and sends them. Non-cube blocks go as model elements; tints (grass, leaves, water, redstone power, stems) are computed from state. The bell body is hand-made because the game draws it in code. **Never commit Minecraft textures, models or jars; nothing from the game ships in the repo.**
- **Wrist (palm) menu on the Quest:** shows while the left palm faces the eyes (`WorldSpaceHud`), with status, Tool (Look/Break/Place), Inventory, server address and password entry on a number pad, and a hotbar.
- **Point and pinch editing:** voxel raycast (`BlockRaycast`), highlight cube, select on pinch release.
- **Players on the table:** names and motion in `PlayerFigures`, smoothed by `FigureMotion` (glide, snap on teleport, walk swing, crouch). With `playerSkins` the mod builds the game's player model itself (`PlayerSkins`: profile skin from textures.minecraft.net only, else the default skin from the UUID, legacy 64x32 converted, overlay layers grown to 0.35 px against z-fighting) and sends it as a look in `entity_models`; the viewer draws it in the mobs' batched mesh. Coloured boxes are the fallback.
- **Mobs on the table:** in single player the mod reads models and textures from the game's renderers on the render thread (`ClientEntityLooks`, client mixins), cuts each face's texture out as 16x16, and the viewer draws all mobs, drops and vehicles in one mesh per frame (`MobFigures`, `EntityMesher`). Dedicated servers send boxes only; extra layers (sheep wool, armour) are missing and some textures look off.
- **Creative inventory:** `InventoryPanel`, a Minecraft-style panel drawn from flat quads (`McGui`) with the game's creative tabs, a 9x5 scrolling grid, scroll bar and hotbar. Icons are real block meshes from `IconMesher`. The `Hotbar` is saved in PlayerPrefs.
- **In-game settings:** `/artable settings|get|set|password|area` (ops) and a screen on K for the single-player or LAN host (`SettingsScreen`, client entrypoint `ArTableClient`) change the password, default area, features and limits through `Settings`; saved to the config and applied live (`RegionStreamer.applySettings`, `StreamServer.changeViewerToken` rechecks connected viewers). Commands must use the game's argument types (`StringArgument`, `IntegerArgument`) and `SuggestionProviders.serverOnly`: Fabric refuses plain Brigadier ones and the world then fails to load (`CommandsTest` checks this).
- **Performance:** the texture array decodes only new PNGs and grows in steps of 32; new textures remesh only sections that use them; meshes carry no normals (the shader is unlit with shading baked into vertex colours).

## Rendering notes (viewer)
- Greedy meshing per 16x16x16 section. Rebuild only sections touched by an update.
- Keep draw calls and triangle counts low. The Quest 2 is a mobile GPU.
- Skip faces hidden between solid blocks. One Texture2DArray (`_ArTableBlocks`, slice 0 white) and one material (`ArTable/VertexColor`) for blocks, icons, GUI quads and figures.
- Never overlap coplanar or near-coplanar faces (under ~1 mm at table scale z-fights on the headset). Stack boxes side by side, or step layers by at least 0.4 mm.
- Put all AR/platform specifics (plane detection, anchoring, input) behind `IPlatformLayer` (plus `IPointerSource`, `IPlatformHud`). Meshing, networking and `ArTable.Core` must not depend on AR or Unity engine classes.

## Milestones (all done)
1. Fabric mod scaffolds and runs. Logs blocks in a region.
2. WebSocket server in the mod. A test client (script) receives snapshots and updates.
3. Unity desktop viewer renders the streamed region in the editor, with no AR yet.
4. AR: anchor the miniature to a table plane (Quest passthrough; ARCore layer also exists).
5. Pose upload and the floating head entity.
6. Pinch to break and place blocks.
7. Multiplayer polish: other players shown on the table, performance tuning.

## Future goals
1. ~~**Block orientation when placing from the headset.**~~ Done: place edits carry the clicked face, hit point and pointing direction, and the server places with `BlockItem.place` through `ViewerPlaceContext`. A manual rotate option could still be added if wanted.
2. ~~**Mobs, not just players.**~~ Done (see Mobs on the table). Could still add render layers (sheep wool, saddles, armour), fix the textures that look wrong, and more animation.
3. ~~**Real player model and skin.**~~ Done (see Players on the table). A cape could still be added.
4. ~~**Changing the viewed area from the headset.**~~ Done: each viewer has its own area (`region_request`, password-protected, limited by `maxRegionWidth`/`maxRegionHeight`; its chunks get a ticket). The viewer loads a section-aligned buffer around its view (`WorldStore.View` inside `Region`, fixed `MeshOrigin`), drags live in Look mode (height optional), fetches only new sections near the edge, resizes from the wrist menu's Area page and keeps the table footprint.
5. ~~**Follow a player.**~~ Done: the wrist menu's Follow page lists every player (`player_list`, nearest first); `follow` makes the server always send that player, and the view keeps them centred (`AreaControl.FollowView`, height slack, `keep` buffer requests, jumps after teleports).

## Working agreements
- The human runs Minecraft, the Unity editor and the headset. Claude Code builds the mod with Gradle, runs tests, builds the APK and fixes compiler errors itself.
- Mod: `cd mod; .\gradlew.bat build` (tests in `build/test-results`); `.\gradlew.bat runClient` to play. Minecraft must be restarted to load mod changes.
- Viewer, headless (fails while the Unity editor has the project open): tests with `Unity.exe -batchmode -projectPath viewer -buildTarget Android -runTests -testPlatform EditMode -testResults <xml> -logFile <log>`; APK with `-quit -executeMethod ArTable.EditorTools.SceneSetup.BuildAndroidApk` (writes `viewer/Builds/ArTable.apk`); rerun `ArTable.EditorTools.QuestSetup.SetUpMetaQuest` after changing scene wiring. Install with `adb install -r` (the Quest is usually on wireless adb).
- Keep `/docs/protocol.md` in sync with the code whenever messages change. The mod and viewer READMEs describe config and controls.
- Write unit tests for meshing, protocol encode/decode and other pure logic (Core). They are the most testable parts.
- Make small, commit-sized changes. Prefer working increments over big rewrites. The user tests on the headset before a commit is pushed; ask before pushing.
- When unsure about a Fabric, Minecraft, or Unity API, read the current docs or source instead of guessing.
