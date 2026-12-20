# AR Table viewer (Unity)

Unity 6000.7.1f1 (Unity 6 LTS), built-in render pipeline. AR Foundation 6.7.1 with Google ARCore 6.7.1.
Active Input Handling is **Both**: AR Foundation's camera tracking uses the Input System, the viewer's
own touch and mouse input the classic `Input` class.

## Run the desktop viewer
1. Start Minecraft with the mod (`mod/`: `.\gradlew.bat runClient`) and open a world.
2. Open this folder in Unity Hub (**Add > Add project from disk**), open `Assets/Scenes/DesktopViewer.unity`, press **Play**.
3. The viewer connects to `ws://localhost:8765`. Change it in the status box (**More**, type, **Connect**); it is remembered.

No Minecraft handy? `cd mod; .\gradlew.bat fakeServer` serves a small made-up world on the same address.

Controls: right-drag orbits, middle-drag pans, scroll zooms, **F** reframes. A status box in the
top-left shows the connection, region, sections and triangle count. The viewer reconnects by itself
if Minecraft is restarted.

## Run on Meta Quest (mixed reality)
Quest 2, Pro, 3 and 3S, through Unity OpenXR: Meta 2.7.0 (passthrough, Space Setup planes, anchors).
Needs the Android Build Support module and the headset in developer mode (Meta Horizon phone app >
Devices > Headset settings > Developer mode), connected by USB with debugging allowed in the headset.

1. In the headset, run Space Setup (**Settings > Environment Setup > Space Setup**, the name varies with
   the Horizon OS version) and mark your table, so the app
   can find it. Without that you can still place the miniature by touching the table with the controller.
2. **AR Table > Set Up Meta Quest** (Vulkan, API 32+, OpenXR with the Meta Quest features and Touch
   controllers, `Assets/Scenes/QuestViewer.unity` first in the build list). It turns ARCore off:
   Android allows one XR provider at a time. **AR Table > Set Up Android AR** switches back.
3. Build: **File > Build Profiles > Android > Build And Run**, or headless
   `Unity.exe -batchmode -quit -projectPath viewer -buildTarget Android -executeMethod ArTable.EditorTools.SceneSetup.BuildAndroidApk`
   then `adb install -r viewer/Builds/ArTable.apk`.
4. In the headset (Library > Unknown sources > AR Table): allow **spatial data**. The panel sits above
   your left hand and shows while that palm faces you (and always while placing). Point at **Server address...**, type the PC's IP on the number pad and press
   **Connect** (port 8765 is added unless you type one; **Keyboard** opens the system keyboard for a PC name).
   Point the right controller at the table and pull the trigger.

Hands or controllers both work (OpenXR Hand Interaction Profile and Oculus Touch profile); for hands,
hand tracking must be on in the headset settings. A pinch while pointing is the trigger.
- Right hand points (laser). Pinch: place the miniature, or press a panel button.
- Pinch with both hands: pull apart or together to resize, twist the pair to turn the miniature.
- Editing: **Password...** on the panel takes `viewerToken` from the mod's `config/artable.json` (number pad, or Keyboard for letters). **Tool** cycles Look, Break and Place. The hotbar under the buttons holds nine blocks: pinch one to place it. **Inventory** opens a creative-style panel in front of you with every block in the game's creative tabs: pinch a tab to switch, the scroll bar above or below its thumb to page, and a block to put it in the selected hotbar slot. The hotbar is remembered. Point at the miniature: the outlined cube is the block that will break (red) or where the new one goes (green). Pinch and let go to do it.
- Changing the area (needs the password): with the **Look** tool, pinch the miniature and drag it like a
  map, live, in any direction: lift your hand to see lower down, lower it to see higher up. The viewer
  loads a section more than it shows on every side and fetches more as you near the edge, keeping what it
  has. **Height: free/locked** on the Area page stops dragging and following from moving up and down
  (remembered). **Follow...** lists every player on the server, nearest first (players in other dimensions
  at the bottom, not choosable): pick one and the view keeps them in the middle of the table as they walk,
  jumping to them if they are far away and catching up after a teleport. Grabbing the map stops following.
  **Area...** on the panel resizes it (width, depth and height in steps of 8, up to
  `maxRegionWidth`/`maxRegionHeight` in the mod's config), moves it up or down, or goes back to the
  **Default area**. A resized area keeps its size on the table (the scale changes instead). Your area is
  remembered and comes back when you reconnect to the same server.
- **Move miniature** on the panel places it again.
- **Head:** on the panel switches the giant floating head players in the game see over the table: Steve,
  Alex, Steve with a VR headset, or a camera (remembered; "default" until you pick one, which is the
  server's choice).
- Controllers also: right thumbstick left/right turns, up/down resizes, **B** places again.

## Run on an Android phone (AR)
Note: ARCore only runs on phones Google has certified. On others the session fails ("Device is not
supported") and Unity's ARCore plugin can crash; there is nothing the app can do about that.

Needs Unity's **Android Build Support** module (with OpenJDK and Android SDK & NDK) and a phone that
supports ARCore, with Developer options and USB debugging on.

1. The phone and the Minecraft PC must be on the same network. The mod listens on all interfaces by
   default (`bindAddress` 0.0.0.0 in `config/artable.json`); allow Java through the Windows firewall
   for private networks when Windows asks. Anyone on that network can then read the region.
2. Set-up (once, or after changing AR settings): **AR Table > Set Up Android AR**. It sets the Android
   player settings (IL2CPP, ARM64, OpenGL ES 3, API 26+), enables ARCore in XR Plug-in Management
   (Required, depth Optional) and creates `Assets/Scenes/ArViewer.unity` as the first build scene.
3. **File > Build Profiles > Android > Switch Platform**, plug the phone in, **Build And Run**.
4. On the phone: tap **More**, type the PC's IP address (e.g. `192.168.1.20`, find it with `ipconfig`),
   tap **Connect**. Move the phone slowly over the table until blue patches appear, then tap one.

The miniature is anchored where you tapped, at 1:50 (one block = 2 cm), facing away from you, so
Minecraft north points away. Pinch to resize, twist two fingers to turn it, **Move miniature** to place
it again. Plane detection stops once it is placed, to save battery.

## Layout
```
Assets/ArTable/Core      Plain C# (no UnityEngine): protocol, world store, WebSocket client, greedy mesher
Assets/ArTable/Viewer    Unity side: RegionViewer, HUD, mesh upload, shader, IPlatformLayer + desktop layer
Assets/ArTable/Platform/ARFoundation   Phone AR layer (planes, tap to place, anchor) and its set-up menu
Assets/ArTable/Platform/MetaQuest      Quest layer (passthrough, controller laser, world-space HUD) and its set-up menu
Assets/ArTable/Editor    AR Table > Create Desktop Viewer Scene
Assets/XR                XR Plug-in Management and ARCore settings (generated by the set-up menu)
Assets/ArTable/Tests     EditMode tests for Core (NUnit)
DotNet/                  Optional: compile and test Core with the .NET SDK, without Unity
```
`ArTable.Core` has `noEngineReferences` set, so meshing and networking cannot depend on Unity or AR
classes. Device specifics go behind `IPlatformLayer` (`Viewer/Platform`); only
the `ArTable.Platform.*` assemblies reference AR Foundation, OpenXR or ARCore, and each compiles only
when its package is installed, so another headset layer can be added the same way.

## Coordinates
Minecraft is right-handed, Unity left-handed. The mesher converts once:
`unity = (x - originX, y - originY, -(z - originZ))`, so Minecraft north is Unity +Z and nothing is mirrored.
The region is centred on the placement point, bottom at y = 0, one Unity unit per block on desktop and
`unitsPerBlock` metres per block in AR (0.02 by default).

## Tests
- In Unity: **Window > General > Test Runner > EditMode > Run All**.
- Headless:
  ```
  Unity.exe -batchmode -projectPath viewer -runTests -testPlatform EditMode -testResults results.xml
  ```
- Without Unity (needs the .NET 10 SDK): `dotnet test viewer/DotNet/ArTable.Core.Tests.csproj`

## Current look
Blocks use the game's own textures and shapes, sent by the mod from the player's game files (flat colours
from `Core/World/BlockAppearance.cs` until they arrive). Other players have their own skins on the game's
player model (hat and jacket layers too), with names above them, walking, turning their heads and crouching;
without skins from the server they are small coloured figures. Animals, monsters, dropped items, boats and minecarts come with the game's models and textures when
the server runs inside the game (single player or a LAN world), with turning heads and walking legs; on a
dedicated server they are boxes the size of each entity. Dropped blocks are small spinning blocks, other
items flat spinning pictures. All of them share one mesh, rebuilt each frame (`MobFigures`), so a herd costs
one draw call.
