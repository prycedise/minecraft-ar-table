# AR Table mod (Fabric)

Minecraft 26.4.1, Fabric Loader 0.20.1, Fabric API 0.170.0+26.4.1, Loom 1.20.2, Gradle 9.9.4, Java 25.
Minecraft 26.x is unobfuscated, so code uses Mojang's names directly (no Yarn).

## Build and run
```
.\gradlew.bat build        # compile + unit tests, jar in build/libs
.\gradlew.bat runClient    # dev client
.\gradlew.bat runServer    # dev server (accept run/eula.txt first)
```

## Viewer server
When a world or server starts, the mod listens on `ws://0.0.0.0:8765` and streams the region to viewers.
Protocol: [docs/protocol.md](../docs/protocol.md).

Test it with the command-line client while a world is open:
```
.\gradlew.bat testClient                                   # snapshot summary, then live block updates
.\gradlew.bat testClient --args="ws://192.168.1.20:8765 --once"   # other PC, exit after snapshot
```

To work on the viewer without starting Minecraft, run the same server with a made-up world
(grass, a pool, a tree, and a block that toggles every second):
```
.\gradlew.bat fakeServer                   # ws://localhost:8765
.\gradlew.bat fakeServer --args="8799"     # another port, e.g. while Minecraft uses 8765
```

## Config
`config/artable.json` (created on first launch, new options added automatically):
`dimension`, `originX/Y/Z` (minimum corner), `sizeX/Y/Z` (default 32), `scanOnStart`,
`bindAddress` (default `0.0.0.0`; `127.0.0.1` for this PC only), `port` (default 8765).

Editing from the table: set `viewerToken` to a password (empty, the default, means watch only) and enter the same password in the viewer. `editDeniedBlocks` lists blocks that can't be placed or broken (command blocks, bedrock, portals, TNT...).

Block textures: read at runtime from your own Minecraft files and sent to viewers; nothing is shipped. In a client (singleplayer or LAN) the game's textures are used automatically; on a dedicated server the mod also tries the official launcher's `versions/<version>/<version>.jar`. `textureSources` lists resource packs (zip or folder) or a client jar to use first. Without any, viewers show flat colours.

Floating head (one per viewer, an item display showing a player head; vanilla clients see it too):
`headEnabled` (default true), `headSkin` (player name whose skin it wears when the viewer has not picked a
head; empty for the default head; each viewer can pick Steve, Alex, a VR headset or a camera from its wrist
menu),
`headMaxDistance` (poses more than this many blocks outside the region are ignored, default 64),
`headTimeoutSeconds` (removed when poses stop for this long, default 3), `headMinSize`/`headMaxSize`
(blocks, default 1 and 24; the viewer sends a size that matches its table scale), `headDefaultSize`,
`headYawOffset` (degrees, if the head faces the wrong way). Heads are removed when the server stops and
any left in a saved world are not loaded again.

Players on the table (viewers draw other players as tiny figures with their names): `playersEnabled`
(default true), `playersMargin` (players up to this many blocks outside the region count too, default 2),
`playersIntervalTicks` (ticks between updates, default 2 = 10 a second; nothing is sent while nobody moves).
Spectators and invisible players are left out.

Player skins (`playerSkins`, default true): players are drawn on the game's player model with their own
skin and the overlay layers (hat, jacket, sleeves, trousers) they have turned on. The mod downloads each
skin from Mojang's texture server (`textures.minecraft.net`, the address in the player's profile, as the
game does; nothing else is asked for). Players without a skin, such as in offline mode or `runClient`, get
the default skin the game would give them, read from the game files. Skins are cached while the server
runs. Turn it off for plain coloured figures and no downloads.

Mobs on the table: animals, monsters, villagers, dropped items, boats and minecarts near the area go with
the players (`mobsEnabled`, default true; `maxMobs` per viewer, default 128). When the server runs inside the
game (single player or a LAN world), the mod takes each one's model and texture from the game's own
renderers, variants included, so they look like the game's in their resting pose (extra layers such as sheep
wool, armour and saddles are not drawn). A dedicated server has no models, so viewers draw boxes the size
of each entity instead.

Areas chosen from the headset: viewers with the password can move and resize their own area (each viewer
separately; the config's region is the default everyone starts with). `maxRegionWidth` (x and z, default
64) and `maxRegionHeight` (default 64) cap the size shown; viewers may load up to 64 blocks more around it so
they can pan without waiting. Areas are kept inside the world's build height. While
a viewer watches an area its chunks stay loaded and ticking (with the mod's own chunk ticket, not saved in
the world), so a far-away area loads and stays live; chunks that were not loaded yet arrive a moment later.

## Commands (op level 2)
- `/artable info`: show the region, viewer server address and connected viewers
- `/artable origin <x y z>`: move the region's minimum corner (uses your current dimension) and save
- `/artable scan`: read every block, log the 20 most common states, write the full list to `artable/region-dump.txt` in the game directory
- `/artable settings`: list the settings that can be changed in game, with their values (the password is
  hidden)
- `/artable set <name> <value>`, `/artable get <name>`: change or show one of them, by its name in
  `config/artable.json` (`viewerToken`, `originX/Y/Z`, `sizeX/Y/Z`, `headEnabled`, `headSkin`,
  `playersEnabled`, `mobsEnabled`, `playerSkins`, `maxRegionWidth`, `maxRegionHeight`, `maxMobs`). Flags
  take on/off. Changes are checked, saved to the config and take effect at once, no restart needed
- `/artable password set <password>`, `/artable password clear`, `/artable password show`: the viewer
  password. Viewers already connected are checked again: one that no longer has the right password can only
  watch (and goes back to the default area). `show` tells only you
- `/artable area here`: centre the default area on you (its floor a quarter of its height below your feet)
- `/artable area size <width> <height> <depth>`: resize the default area

Settings screen: in single player, or as the host of a LAN world, press **K** (change it under Controls,
"AR Table") for a screen with the same settings: password, default area (with "Centre the area on me"),
features and limits. Done applies and saves the changes; anything refused is shown in red. On someone
else's server the screen only points to the commands.

With `scanOnStart` on, a scan runs once when the server (or singleplayer world) has started.
