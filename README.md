# Minecraft AR Table

See a live piece of your Minecraft world as a miniature on a real table, in mixed reality. Walk around
it, break and place blocks with your hands, and watch changes from the game appear as they happen.
Players in Minecraft see you as a giant floating head over the build.

A Fabric mod streams a region of the world (32x32x32 blocks by default) over WebSocket to a Unity app on
a Meta Quest. The PC does the heavy work; the headset renders and sends input.

## What it does
- **Live miniature:** the region is drawn with greedy meshing at about 1:50 (one block = 2 cm) and
  anchored to your table through passthrough. Block changes in the game show up straight away.
- **Real textures and shapes:** block textures and models come from your own Minecraft files at
  runtime. Slabs, stairs, plants, fences and redstone have their real shapes.
- **Hands or controllers:** point with your right hand and pinch. Pinch with both hands to resize and
  turn the miniature.
- **Break and place blocks** from the table, protected by a password and checked by the server.
- **Floating head:** your headset's position becomes a giant player head in the world, facing where
  you look.
- **Wrist menu:** turn your left palm towards you for the panel (server address, password, tools).

## Requirements
- Minecraft Java Edition 26.4.1 with Fabric Loader 0.20.1 and Fabric API, Java 25.
- Meta Quest 2, Pro, 3 or 3S in developer mode, on the same network as the PC.
- To build the viewer yourself: Unity 6000.7.1f1 with Android Build Support.

## Quick start
1. **Run the mod.** `cd mod`, then `.\gradlew.bat runClient` starts Minecraft with the mod (or copy
   the built jar from `mod/build/libs` into your Fabric `mods` folder). Open a world.
2. **Pick the region and a password.** Edit `config/artable.json` (made on first launch): `originX/Y/Z`
   is the region's lowest corner, and `viewerToken` is the password for editing (empty = watch only).
   Restart Minecraft after changes. Allow Java through the Windows firewall on private networks.
3. **Install the app.** Build `viewer/Builds/ArTable.apk` (see [viewer/README.md](viewer/README.md)),
   then `adb install -r viewer/Builds/ArTable.apk`. Open **AR Table** from Unknown Sources in the
   headset and allow spatial data.
4. **Connect.** Turn your left palm towards you, point at **Server address...**, type the PC's IP
   (`ipconfig` shows it) and press **Connect**. Point at the table and pinch to place the miniature.
5. **Edit.** **Password...** takes your `viewerToken`. **Tool** cycles Look, Break and Place, and
   **Block** picks what to place. Point at a block (red outline: break, green: place there), pinch and
   let go.

No Minecraft handy? `cd mod; .\gradlew.bat fakeServer` serves a small made-up world, and the Unity
editor has a desktop viewer (`viewer/Assets/Scenes/DesktopViewer.unity`).

## About the textures
No Minecraft textures or models are included in this repository or the app. The mod reads them at
runtime from the Minecraft client on your PC (or from resource packs you list in `textureSources`) and
sends them to your headset over your own network. On a dedicated server without a client installed,
blocks show flat colours.

## Security
The connection is plain `ws://` on your local network. Anyone on that network can watch the region.
Editing needs `viewerToken`, which is sent unencrypted, so treat it as a latch for a home network, not
real security. Set `bindAddress` to `127.0.0.1` to allow this PC only.

## Repository
```
mod/      Fabric mod (Java): region streaming, WebSocket server, edits, floating head, textures
viewer/   Unity 6 app (C#): meshing, rendering, Quest passthrough, hand input, wrist menu
docs/     Protocol spec (protocol.md)
```
More detail: [mod/README.md](mod/README.md) (config, test client), [viewer/README.md](viewer/README.md)
(building, controls, phone AR), [docs/protocol.md](docs/protocol.md) (messages).

Tests: `cd mod; .\gradlew.bat build` runs the mod tests. The viewer's tests run in Unity's Test Runner
(EditMode), or headless with `-runTests -testPlatform EditMode`.

## Status
Done: the mod, streaming, desktop viewer, Quest AR anchoring, floating head, editing, textures and
block shapes. Next: other players shown as tiny figures on the table, and performance tuning. An
Android phone (ARCore) layer exists too, but only works on ARCore-certified phones.
