# Viewer protocol, version 0

WebSocket between the mod (server) and the viewer (client). Every frame is a UTF-8 JSON **text** frame
holding one object with a string `type`. Unknown fields must be ignored, so fields can be added without
bumping the version.

- Default address: `ws://<pc-ip>:8765`. Set `bindAddress` and `port` in `config/artable.json`.
- Implementation: `mod/src/main/java/com/mcartable/protocol/Protocol.java` (encode/decode),
  `SectionSnapshot.java` (section encoding), `net/StreamServer.java` (session handling).
- Coordinates are integer world block coordinates unless stated otherwise.
- Block states are strings in Minecraft's command syntax, e.g.
  `minecraft:oak_stairs[facing=north,half=bottom,shape=straight,waterlogged=false]`.

## Session

```
viewer                                server
  | hello {protocol, client}  ------>  |
  | <------  hello {protocol, server, minecraft}
  | <------  region_info {..., sectionCount: N}
  | <------  section_snapshot  x N
  | <------  entities  (soon after the snapshot, then whenever players or mobs near the region change;
  |                     entity_models first when it uses models the viewer lacks)
  | <------  block_update ...  (any time after the snapshot)
  | <------  section_snapshot  (again, for sections whose chunk was not loaded yet, once it loads)
  | <------  region_info + N x section_snapshot again if the region moves
  | region_request  ------>            |  (with the password: move or resize this viewer's own area)
```

Each viewer has its own area. It starts as the server's default region (from `config/artable.json`) and
can be changed with `region_request`; everything the server sends a viewer (snapshots, block updates,
players) is about that viewer's area. Below, "the region" means the viewer's area.

1. The viewer must send `hello` first. Anything else first gets an `error` and the connection is closed.
2. If `protocol` does not equal the server's version, the server sends `error` and closes the connection.
3. The server replies `hello`, then `region_info`, then exactly `sectionCount` `section_snapshot` messages.
4. After that it sends `block_update` whenever blocks inside the region change (batched once per game tick,
   20 per second at most).
5. A new `region_info` means "throw away everything and rebuild": the region moved (`/artable origin`,
   `/artable area`, the settings screen, or
   the viewer's `region_request`) or too many blocks changed in one tick (more than 4096). The
   `section_snapshot` messages follow as in step 3. The exception is a `region_info` with `"keep": true`
   (see `region_request`), which keeps what is still inside the new region.
6. The server never loads chunks on the spot for a snapshot: a section whose chunk is not loaded yet is sent
   as air, and sent again once the chunk has loaded (the server keeps viewers' areas loaded). A
   `section_snapshot` after the first `sectionCount` simply replaces that section.

A malformed message after `hello` gets an `error` reply; the connection stays open.

## Server to viewer

### `hello`
```json
{"type": "hello", "protocol": 0, "server": "artable 0.1.0", "minecraft": "26.4.1"}
```

### `region_info`
```json
{
  "type": "region_info",
  "dimension": "minecraft:overworld",
  "origin": {"x": -4, "y": 81, "z": -8},
  "size": {"x": 32, "y": 32, "z": 32},
  "paletteVersion": "26.4.1",
  "sectionCount": 27,
  "area": {"own": false, "maxWidth": 64, "maxHeight": 64}
}
```
`origin` is the region's minimum corner (inclusive); the region covers `origin` to `origin + size - 1`.
`paletteVersion` is the Minecraft version the block state names come from.
`sectionCount` is how many `section_snapshot` messages follow.
`area` is only there for viewers that may change their area (they sent the right `token`): `own` is true
when this is the viewer's own area rather than the server's default, and `maxWidth` (x and z) and
`maxHeight` are the largest size `region_request` accepts (`maxRegionWidth`/`maxRegionHeight` in the config).

### `section_snapshot`
```json
{
  "type": "section_snapshot",
  "section": {"x": 0, "y": 5, "z": -1},
  "palette": ["minecraft:air", "minecraft:oak_log[axis=y]"],
  "indices": [300, 0, 1, 1, 3795, 0]
}
```
- `section` is in section coordinates: block coordinate divided by 16, rounded down
  (`floor(block / 16)`). The section covers blocks `section * 16` to `section * 16 + 15` on each axis.
- One snapshot is sent for every section the region touches, even partly.
- `palette` lists the distinct block states in this section.
- `indices` is run-length encoded as a flat list of pairs: `[length, paletteIndex, length, paletteIndex, ...]`.
  The lengths add up to exactly 4096.
- Block order is **x fastest, then z, then y**. Local index = `(ly * 16 + lz) * 16 + lx`, where
  `lx = x - section.x * 16` (same for y and z).
- Positions outside the region are sent as `minecraft:air`. Viewers should also clip to the region bounds.

### `block_update`
```json
{"type": "block_update", "blocks": [{"x": 3, "y": 85, "z": 0, "state": "minecraft:stone"}]}
```
The current state of every block that changed inside the region since the last update. Only sent after
the snapshot is complete.

### `block_textures`
```json
{"type": "block_textures",
 "textures": {"minecraft:block/grass_block_top": "<base64 PNG>", "minecraft:block/dirt": "<base64 PNG>"},
 "blocks": {"minecraft:grass_block[snowy=false]": [
   ["minecraft:block/dirt", 0], ["minecraft:block/grass_block_top", 0, "#91bd59"],
   ["minecraft:block/grass_block_side", 0], ["minecraft:block/grass_block_side", 0],
   ["minecraft:block/grass_block_side", 0], ["minecraft:block/grass_block_side", 0]]}}
```
Sent before the `section_snapshot`s or `block_update` that first use a block state, only with what this
viewer has not had yet. Each state lists six faces in the order down, up, north, south, west, east:
`[texture, rotation, tint]`. `rotation` is clockwise quarter turns seen from outside, relative to the
unrotated texture, whose top points north on the up face, south on the down face and up on the sides.
`tint` (optional, `#rrggbb`) multiplies the texture (grass, leaves, water; plains colours). `textures`
holds PNGs; animated ones are vertical strips and the viewer uses the top frame. States the server has
no textures for are left out and keep their flat colour.

Blocks that are not plain cubes (slabs, stairs, paths, plants, repeaters, fences...) come as an object
with their model's boxes instead of six faces:
```json
"minecraft:oak_slab[type=bottom,waterlogged=false]": {"elements": [
  {"from": [0, 0, 0], "to": [16, 8, 16],
   "rotation": {"axis": "y", "angle": 45, "origin": [8, 8, 8], "rescale": true},
   "x": 90, "y": 270,
   "faces": {"up": {"texture": "minecraft:block/oak_planks", "uv": [0, 0, 16, 16],
                    "rotation": 1, "tint": "#91bd59", "cull": "up"}}}]}
```
Units are texels (16 per block), axes as in Minecraft. `rotation` (optional) is the box's own rotation;
`x`/`y` (optional, multiples of 90) the blockstate's rotation of the whole model, applied after it, x
first. Each face gives its texture, `uv` as `[u1, v1, u2, v2]` (v down; defaults already filled in),
optional clockwise quarter turns, tint, and `cull`: skip the face when the neighbour that way is solid.
Multipart blocks (fences, walls) list the boxes of every part that applies.

Textures are read at runtime from the player's own game files (the client jar, or resource packs named
in `textureSources`); none are shipped with the mod or viewer.
### `block_catalog`
```json
{"type": "block_catalog", "tabs": [
  {"name": "Building Blocks", "blocks": [["minecraft:stone", "Stone"],
     ["minecraft:oak_stairs[facing=north,half=bottom,shape=straight,waterlogged=false]", "Oak Stairs"]]},
  {"name": "Redstone Blocks", "blocks": [["minecraft:lever[face=wall,facing=north,powered=false]", "Lever"]]}]}
```
The blocks a viewer can place from its inventory, sent once per connection right after the first
snapshot. Tabs and order are the game's creative tabs, keeping only items that place a block (default
state) and leaving out `editDeniedBlocks` and operator-only tabs. Each block is `[state, display name]`.
Viewers ask for the icons' textures with `textures_request`.

### `error`
```json
{"type": "error", "message": "first message must be hello"}
```

### `entities`
```json
{"type": "entities", "players": [
  {"id": "069a79f4-44e9-4726-a5be-fca90e38aaf5", "name": "Notch",
   "position": {"x": 10.12, "y": 64.0, "z": -4.0}, "yaw": -45.0, "headYaw": 30.1, "pitch": 12.5,
   "sneaking": true}]}
```
The players near the region, for the tiny figures on the table. The list is complete each time: a player
missing from it has left, and an empty list means nobody is near.
- Sent at most every `playersIntervalTicks` game ticks (default 2, so 10 a second), and only when the
  list changed. Viewers should smooth the movement in between. A viewer also gets the current list at the
  next update after its snapshot (and after each resnapshot); a new `region_info` means "no players" until then.
- Included: players in the streamed dimension within `playersMargin` blocks (default 2) of the region,
  except spectators and invisible players. Off with `playersEnabled: false` in `config/artable.json`.
- `id` is the player's UUID, `position` their feet in world coordinates, rounded to 1/100 block.
- `yaw` is the body's facing, `headYaw` the head's, `pitch` the head's tilt, all Minecraft angles in
  degrees rounded to 1/10 (see `pose`). `headYaw` may be left out (same as `yaw`).
- `sneaking` is only present when true.
- `look` (optional) names the player's skinned model in `entity_models` (sent before the first `entities`
  that uses it), like a mob's. Its key is `player/<skin hash>/<slim|wide>/<layers>`, where `layers` are the
  overlay layers the player shows (the game's model-part bits: 2 jacket, 4 left sleeve, 8 right sleeve,
  16 left trouser leg, 32 right trouser leg, 64 hat). The model is the game's player model with the
  game's part names (`head`, `hat`, `body`, `jacket`, `left_arm`, `left_sleeve`, ...), drawn at 15/16 size;
  crouching uses the game's humanoid pose. The skin comes from the player's profile, downloaded from
  Mojang's texture server; without one (offline mode), or until it has downloaded, it is the default skin
  the game picks from the player's UUID. Left out with `playerSkins: false` or when there are no game files
  to read the default skins from: viewers then draw plain figures.

Other entities come in the same message as `mobs` (left out when there are none):
```json
{"type": "entities", "players": [], "mobs": [
  {"id": "5d1b...", "type": "minecraft:cow", "position": {"x": 3.5, "y": 64.0, "z": 7.25},
   "yaw": 90.0, "headYaw": 110.0, "pitch": 0.0, "size": [0.9, 1.4],
   "look": "3|minecraft:textures/entity/cow/temperate_cow.png", "scale": 0.5},
  {"id": "a0c2...", "type": "minecraft:item", "position": {"x": 1.2, "y": 64.0, "z": 2.9},
   "yaw": 0.0, "headYaw": 0.0, "pitch": 0.0, "size": [0.25, 0.25], "item": "minecraft:item/diamond"}]}
```
- Included: living entities other than players (animals, monsters, villagers, golems, armour stands),
  dropped items, boats and minecarts, near the region like players, at most `maxMobs` (default 128) per
  viewer. Off with `mobsEnabled: false`. Invisible entities are left out.
- `yaw` is the body's facing (for living things), `size` the hitbox width and height in blocks.
- `look` (optional) names a model from `entity_models`, sent before the first `entities` that uses it;
  `scale` (default 1) is the size factor the game draws it with (babies of some kinds, slimes). Without a
  look, draw a box of `size`. Looks are only available where the game's client code runs the server
  (single player, LAN worlds); a dedicated server sends none.
- A dropped item has `block` (a block state; its textures come in `block_textures` first) or `item` (a
  texture whose PNG comes in `entity_models` first), or neither.

### `player_list`
```json
{"type": "player_list", "players": [
  {"id": "069a79f4-44e9-4726-a5be-fca90e38aaf5", "name": "Notch", "dimension": "minecraft:overworld",
   "position": {"x": 120, "y": 64, "z": -38}}]}
```
Every player on the server (all dimensions, not spectators), for choosing whom to `follow`. Positions are
rounded to whole blocks. Checked about once a second (with `playersEnabled`) and sent only when it changed.

### `entity_models`
```json
{"type": "entity_models",
 "textures": {"minecraft:textures/entity/cow/temperate_cow.png#0,0,8,8": "<base64 PNG>"},
 "models": {"3|minecraft:textures/entity/cow/temperate_cow.png": {
   "texture": "minecraft:textures/entity/cow/temperate_cow.png",
   "placement": {"lift": 1.501},
   "parts": [{"name": "root", "pivot": [0, 0, 0], "children": [
     {"name": "head", "pivot": [0, 4, -8], "rotation": [0.0, 0.0, 0.0],
      "cubes": [[{"texture": "minecraft:textures/entity/cow/temperate_cow.png#0,0,8,8",
                  "corners": [4, -4, -6, 0, 0,  -4, -4, -6, 1, 0,  -4, 4, -6, 1, 1,  4, 4, -6, 0, 1]}]]}]}]}}}
```
Entity models as the game draws them, in its resting pose, sent once per connection before first use.
- Model space is the game's: sixteenths of a block, y down, the front towards -z. Each part has a `pivot`
  and `rotation` (radians, applied z, then y, then x) relative to its parent, optional `scale`, boxes
  (`cubes`, each a list of faces) and `children`. `name` is the game's part name (`head`, `left_front_leg`,
  `right_arm`...), which viewers use to turn heads and swing legs.
- Each face has four `corners` of x, y, z, u, v, anticlockwise seen from outside. Its `texture` is that
  face's rectangle of the entity texture, cut out and scaled to 16x16 (named `<texture>#x,y,w,h`); u and v
  go from 0 to 1 across the cut-out, v down.
- To draw: the game flips model space to the world with x and y negated, then lifts it by `placement.lift`
  blocks (1.501 for living things), turns it by `placement.turn` degrees about the vertical (boats: 90) and
  turns the whole by 180 - `yaw`, after moving it by `placement.offset` blocks (boats and minecarts float
  0.375 up). The entity's `scale` applies to all of it.
- `textures` may also hold flat item textures for `mobs` entries' `item`.
- Extra layers (sheep wool, armour, saddles, glowing eyes) are not included.

## Viewer to server

### `hello`
```json
{"type": "hello", "protocol": 0, "client": "android-viewer", "token": "secret"}
```
`token` (optional) is the viewer password, `viewerToken` in `config/artable.json`. Without it, or with the
wrong one, the viewer can watch but not edit. If the password is changed in game while viewers are
connected, each is checked again with the token it sent; one whose rights change gets a fresh `region_info`
and snapshot (without `area` if it lost them, and on the default area).

`region` (optional, with the password) asks to start with that area, usually the one the viewer had last
time: `"region": {"origin": {"x": 200, "y": 60, "z": -40}, "size": {"x": 48, "y": 32, "z": 48}}`. It is
checked like a `region_request`; if it is refused the viewer silently gets the default area.

### `pose`
```json
{"type": "pose", "position": {"x": 193.4, "y": 101.2, "z": 205.9}, "yaw": 135.0, "pitch": 20.5, "headSize": 11.0}
```
Where the viewer's device (the user's head) is, sent about 20 times a second while the miniature is placed.
- `position` is in **world** block coordinates, as decimals. The viewer does the table-to-world mapping
  (`world = origin + (device - tableAnchor) / scale`), so the server needs no table knowledge.
- `yaw` and `pitch` are Minecraft angles in degrees: yaw 0 faces +Z (south), 90 faces -X (west);
  pitch +90 looks straight down. The server wraps yaw to -180..180 and clamps pitch to -90..90.
- `headSize` (optional) is how big the user's head is in blocks at the current scale, so the head entity
  can match the miniature. The server clamps it to a configured range.
- All numbers must be finite.

The server shows one floating player head per viewer at the pose. Poses far from the region
(`headMaxDistance` blocks in `config/artable.json`) are ignored. The head is removed when the viewer
disconnects or stops sending poses for `headTimeoutSeconds`.

### `edit`
```json
{"type": "edit", "action": "place", "x": 190, "y": 70, "z": 200, "state": "minecraft:oak_planks"}
{"type": "edit", "action": "break", "x": 190, "y": 70, "z": 200}
```
Breaks or places one block, in world coordinates. `state` is required for `place` and ignored for `break`.

A `place` can say how it was aimed, so the block is oriented the way the game would place it:
```json
{"type": "edit", "action": "place", "x": 190, "y": 70, "z": 200, "state": "minecraft:oak_stairs",
 "face": "north", "hit": {"x": 190.25, "y": 70.75, "z": 201.0}, "yaw": 170.0, "pitch": 35.0}
```
- `face` is the side of the pointed-at block the new one goes against; the new block is at `x, y, z`,
  one step out from that face. One of `down`, `up`, `north`, `south`, `west`, `east`.
- `hit` (optional) is where the pointer touched that face, in world coordinates. It picks slab halves,
  stair halves, wall or floor torches and so on. Points more than a block from the face are ignored.
- `yaw` and `pitch` are the pointing direction as Minecraft angles (see `pose`): stairs, furnaces,
  pistons and similar blocks face from it.

With `face`, the server places the block with the game's own placement code (`BlockItem.place`), so only
the block's id matters and its state comes from the aim; doors and beds get their other half, and spots
the block cannot survive in, or that an entity stands in, are refused. If the pointed-at block is
replaceable (tall grass), it is replaced instead, as in the game. Without `face`, `state` is placed as
given.
The server applies it only if the viewer sent the right `token` in its `hello` (editing is off while
`viewerToken` is empty), the position is inside the region, the block is not in `editDeniedBlocks`, and,
for `place`, the target is air or replaceable. A refused edit gets an `error` reply; an applied one comes
back as a normal `block_update` to every viewer whose area holds it.

### `textures_request`
```json
{"type": "textures_request", "states": ["minecraft:tnt", "minecraft:oak_slab[type=bottom,waterlogged=false]"]}
```
Asks for the textures of block states the viewer has not seen in the region yet (inventory icons), at
most 512 per message. The server answers with one `block_textures` holding what this viewer is missing
(nothing if it already has them all, or the server has no textures). Allowed any time after `hello`.

### `region_request`
```json
{"type": "region_request", "origin": {"x": 200, "y": 60, "z": -40}, "size": {"x": 48, "y": 32, "z": 48}}
{"type": "region_request", "reset": true}
```
Moves or resizes this viewer's own area (other viewers keep theirs); `reset` goes back to the server's
default area. Needs the right `token` in the `hello`, like edits. The size may be up to 64 blocks more than
`maxWidth` along x and z and `maxHeight` along y (see `region_info`): viewers load a buffer around what they
show. The server moves the area up or down if needed to keep it inside the world's build height. On success
the server sends `region_info` and the snapshot for the new area; otherwise an `error` (`area refused: ...`)
and the area stays as it was.

With `"keep": true` the viewer keeps what it already has: the server answers with `region_info` carrying
`"keep": true`, and `sectionCount` counts only the sections that follow, which are the sections of the new
area that are not wholly inside both the old and the new area. The viewer drops the sections the new area
no longer touches and keeps the rest. The Unity viewer loads its view plus one section on every side, lined
up with sections, shows only the view (clipping it itself, so dragging is instant), and asks for a new buffer
with `keep` when the view comes within 8 blocks of the loaded edge; then only the new sections travel.

### `follow`
```json
{"type": "follow", "player": "069a79f4-44e9-4726-a5be-fca90e38aaf5"}
{"type": "follow"}
```
The viewer follows a player (by UUID), or stops without `player`. From then on that player is in every
`entities` message to this viewer wherever they are, so the viewer can keep them in the middle of its area
even after a teleport (it moves its view, and asks for a new buffer with `region_request` when needed).
Allowed any time after `hello`; forgotten when the connection closes.

### `head`
```json
{"type": "head", "style": "headset"}
{"type": "head"}
```
Picks the look of this viewer's floating head in the game: `steve`, `alex` (the game's default skins),
`headset` (Steve wearing a VR headset) or `camera` (custom head textures on Mojang's texture server).
Without `style`, the server's default (the config's `headSkin` player, or a plain head). Any other style is
an `error`. Allowed any time after `hello` (no password needed); the head changes on the next tick, and
the choice is forgotten when the connection closes, so viewers send it again after each `hello`.

## Security note

With the default `bindAddress` of `0.0.0.0`, anyone on the same network can connect and watch the region.
Set `bindAddress` to `127.0.0.1` to allow only this PC. Editing needs `viewerToken`, which travels
unencrypted (`ws://`), so treat it as a door latch for a home network, not real security.
Anyone with the password can also move their area anywhere in the world, which makes the server load (and
generate, if new) the chunks under it, up to about 80 chunks per viewer with the default limits.
