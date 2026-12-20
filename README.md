# Minecraft AR Table

See a live piece of your Minecraft world as a miniature on a real table, in mixed reality. Walk around
it, drag it like a map, break and place blocks with your hands, and watch players, animals and changes
from the game appear as they happen. Players in Minecraft see you as a giant floating head over the build.

A Fabric mod streams the world around your chosen area over WebSocket to a Unity app on a Meta Quest. The
PC does the heavy work; the headset renders and sends input.

## What it does
- **Live miniature:** the area (32x32x32 blocks to start, resizable) is drawn with greedy meshing at
  about 1:50 (one block = 2 cm) and anchored to your table through passthrough. Block changes in the game
  show up straight away.
- **Real textures and shapes:** block textures and models come from your own Minecraft files at
  runtime. Slabs, stairs, plants, fences and redstone have their real shapes.
- **Move around the world:** with the Look tool, pinch the miniature and drag it like a map, live, up and
  down too (or lock the height). The headset loads a little more than it shows, so dragging is instant
  and only new parts of the world travel. Resize the area from the wrist menu; each headset has its own.
- **Follow a player:** pick anyone on the server from a list, nearest first, and the table keeps them in
  the middle as they walk, even after a teleport.
- **Players and mobs:** other players appear with their own skins on the game's player model, with their
  names above them, walking, looking around and crouching. Animals, monsters, villagers,
  dropped items, boats and minecarts show with the game's own models and textures (in single player and
  LAN worlds; boxes on a dedicated server), turning their heads and walking.
- **Hands or controllers:** point with your right hand and pinch. Pinch with both hands to resize and
  turn the miniature.
- **Build from the table:** break blocks, or place them from a creative inventory laid out like the
  game's, with a hotbar. Blocks face the way the game would place them. Protected by a password and
  checked by the server.
- **Floating head:** your headset's position becomes a giant player head in the world, facing where
  you look.
- **Wrist menu:** turn your left palm towards you for the panel: status, tools, inventory, area, follow,
  server address and password.

## Requirements
- Minecraft Java Edition 26.4.1 with Fabric Loader 0.20.1 and Fabric API, Java 25.
- Meta Quest 2, Pro, 3 or 3S in developer mode, on the same network as the PC.
- To build the viewer yourself: Unity 6000.7.1f1 with Android Build Support.

## Quick start
Download `artable-<version>.jar` and `ArTable-<version>.apk` from the
[latest release](https://github.com/prycedise/minecraft-ar-table/releases/latest), or build them yourself
(below).

1. **Install the mod.** Install [Fabric Loader](https://fabricmc.net/use/installer/) for Minecraft 26.4.1,
   then put the release jar and [Fabric API](https://modrinth.com/mod/fabric-api) in your `mods` folder.
   Start Minecraft with the Fabric profile and open a world. (From source: `cd mod`, then
   `.\gradlew.bat runClient`, or copy the jar from `mod/build/libs`.)
2. **Pick a starting area and a password.** In the game, press **K** for the AR Table settings (single
   player or LAN host), or use `/artable password set <password>` and `/artable area here`. The password is
   for editing and moving the area (none = watch only). Everything is saved in `config/artable.json`. Allow
   Java through the Windows firewall on private networks.
3. **Install the app.** Put the headset in developer mode (Meta Horizon phone app, Devices, Developer
   mode), connect it to the PC with USB and run `adb install -r ArTable-<version>.apk` (adb comes with
   Android's platform tools; SideQuest or Meta Quest Developer Hub can install an APK too). To build the
   APK yourself, see [viewer/README.md](viewer/README.md). Open **AR Table** from Unknown Sources in the
   headset and allow spatial data.
4. **Connect.** Turn your left palm towards you, point at **Server address...**, type the PC's IP
   (`ipconfig` shows it) and press **Connect**. Point at the table and pinch to place the miniature.
5. **Edit.** **Password...** takes the password you set in step 2. **Tool** cycles Look, Break and Place;
   **Inventory** opens the block picker and fills the hotbar. Point at a block (red outline: break,
   green: place there), pinch and let go.
6. **Explore.** With the Look tool, pinch the table and drag. **Area...** resizes the area, locks the
   height and opens **Follow...** to pick a player.

No Minecraft handy? `cd mod; .\gradlew.bat fakeServer` serves a small made-up world, and the Unity
editor has a desktop viewer (`viewer/Assets/Scenes/DesktopViewer.unity`).

## About the textures and models
No Minecraft textures, models or game files are included in this repository or the app. The mod reads
them at runtime from the Minecraft client on your PC (or from resource packs you list in
`textureSources`) and sends them to your headset over your own network. Mob models come from the running
game's renderers, so they are only there when the server runs inside the game. On a dedicated server
without a client installed, blocks show flat colours and mobs are boxes.

## Security
The connection is plain `ws://` on your local network. Anyone on that network can watch the default area.
Editing and moving the area need `viewerToken`, which is sent unencrypted, so treat it as a latch for a
home network, not real security. Anyone with the password can also look anywhere in the world, which
makes the server load those chunks. Set `bindAddress` to `127.0.0.1` to allow this PC only.

## Repository
```
mod/      Fabric mod (Java): streaming, WebSocket server, edits, floating head, textures, entity models
viewer/   Unity 6 app (C#): meshing, rendering, Quest passthrough, hand input, wrist menu, inventory
docs/     Protocol spec (protocol.md)
```
More detail: [mod/README.md](mod/README.md) (config, test client), [viewer/README.md](viewer/README.md)
(building, controls, phone AR), [docs/protocol.md](docs/protocol.md) (messages).

Tests: `cd mod; .\gradlew.bat build` runs the mod tests. The viewer's tests run in Unity's Test Runner
(EditMode), or headless with `-runTests -testPlatform EditMode`.

## Status
All the original milestones are done, plus a creative inventory, game-style block placement, moving and
resizing the area from the headset, mobs on the table, following a player and players' own skins. Ideas
for next: capes, mob layers (sheep wool, armour, saddles) and more animation. An Android phone (ARCore) layer
exists too, but only works on ARCore-certified phones.
