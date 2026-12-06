# My Mod

One short paragraph for players: what the mod adds and how it feels in game. No code, no internals.

![What the player sees](screenshots/1-main.png)

## How it works
- Where to find it (blueprint book page, crafting recipe, key).
- What each action does, in the order a player meets it.
- What the game shows you (props, particles, native prompts), not what the code does.

## Settings
Open **Mods > My Mod > Settings** in the title menu. List each option with its default.

## Languages
Follows the game language. List the languages that are translated.

## Multiplayer
Works in single player and multiplayer. Every player needs the mod. (Or: client-side only, each player can use it on their own.)

## Install
Requires [RedLoader](https://github.com/ToniMacaroni/RedLoader) 0.8.6. Extract the zip into the game folder, so `Mods/MyMod.dll` and `Mods/MyMod/manifest.json` end up in `Sons Of The Forest/Mods`.

## Building
```
dotnet build -c Release -p:GameDir="<GameDir>"
```
The zip is written to `ReleaseBuild/MyMod.zip`.

## License
MIT
