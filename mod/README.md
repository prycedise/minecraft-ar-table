# AR Table mod (Fabric)

Minecraft 26.4.1, Fabric Loader 0.20.1, Fabric API 0.170.0+26.4.1, Loom 1.20.2, Gradle 9.9.4, Java 25.
Minecraft 26.x is unobfuscated, so code uses Mojang's names directly (no Yarn).

## Build and run
```
.\gradlew.bat build        # compile + unit tests, jar in build/libs
.\gradlew.bat runClient    # dev client
.\gradlew.bat runServer    # dev server (accept run/eula.txt first)
```

## Config
`config/artable.json` (created on first launch):
`dimension`, `originX/Y/Z` (minimum corner), `sizeX/Y/Z` (default 32), `scanOnStart`.

## Commands (op level 2)
- `/artable info`: show the region
- `/artable origin <x y z>`: move the region's minimum corner (uses your current dimension) and save
- `/artable scan`: read every block, log the 20 most common states, write the full list to `artable/region-dump.txt` in the game directory

With `scanOnStart` on, a scan runs once when the server (or singleplayer world) has started.
