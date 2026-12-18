# AR Table viewer (Unity)

Unity 6000.7.1f1 (Unity 6 LTS), built-in render pipeline, classic input.

## Run the desktop viewer
1. Start Minecraft with the mod (`mod/`: `.\gradlew.bat runClient`) and open a world.
2. Open this folder in Unity Hub (**Add > Add project from disk**), open `Assets/Scenes/DesktopViewer.unity`, press **Play**.
3. The viewer connects to `ws://localhost:8765` (change it on the **AR Table** object, `RegionViewer` component).

No Minecraft handy? `cd mod; .\gradlew.bat fakeServer` serves a small made-up world on the same address.

Controls: right-drag orbits, middle-drag pans, scroll zooms, **F** reframes. A status box in the
top-left shows the connection, region, sections and triangle count. The viewer reconnects by itself
if Minecraft is restarted.

## Layout
```
Assets/ArTable/Core      Plain C# (no UnityEngine): protocol, world store, WebSocket client, greedy mesher
Assets/ArTable/Viewer    Unity side: RegionViewer, mesh upload, shader, platform layer (desktop for now)
Assets/ArTable/Editor    AR Table > Create Desktop Viewer Scene
Assets/ArTable/Tests     EditMode tests for Core (NUnit)
DotNet/                  Optional: compile and test Core with the .NET SDK, without Unity
```
`ArTable.Core` has `noEngineReferences` set, so meshing and networking cannot depend on Unity or AR
classes. Device specifics go behind `IPlatformLayer` (`Viewer/Platform`).

## Coordinates
Minecraft is right-handed, Unity left-handed. The mesher converts once:
`unity = (x - originX, y - originY, -(z - originZ))`, so Minecraft north is Unity +Z and nothing is mirrored.
The region is centred on the placement point, bottom at y = 0, one Unity unit per block on desktop.

## Tests
- In Unity: **Window > General > Test Runner > EditMode > Run All**.
- Headless:
  ```
  Unity.exe -batchmode -projectPath viewer -runTests -testPlatform EditMode -testResults results.xml
  ```
- Without Unity (needs the .NET 10 SDK): `dotnet test viewer/DotNet/ArTable.Core.Tests.csproj`

## Current look
Blocks are flat colours (`Core/World/BlockAppearance.cs`) with Minecraft-style face shading, and every
block is drawn as a full cube. Small plants, torches, flowers and similar are not drawn yet. A texture
atlas comes later; Minecraft's textures can't be shipped, so they would be read from the player's own game files.
