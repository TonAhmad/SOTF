---
name: sotf-mods
description: Build, test, publish and maintain Sons of the Forest (SotF) mods with RedLoader 0.8.6 and SonsSdk. Use whenever the task involves a Sons of the Forest mod or the game's code, RedLoader, SonsSdk, SonsMod, sotf-mods.com, Il2Cpp interop (Il2CppInterop wrappers of a Unity IL2CPP game), HarmonyX patches on game classes, Photon Bolt multiplayer in SotF, or debugging a SotF mod (Latest.log, crashes, desync). Covers environment setup, project scaffolding, finding game APIs, gameplay recipes, performance, multiplayer, in-game testing, packaging, publishing on sotf-mods.com and maintenance.
---

# Sons of the Forest modding

Sons of the Forest is a Unity 2022.2 **IL2CPP** game (Steam AppID 1326470). Mods are C# `net6` dlls loaded by **RedLoader 0.8.6** (a MelonLoader fork) and written against its SDK, **SonsSdk**. Game code is reached through generated interop wrappers, patched with HarmonyX, and networked with Photon Bolt. Mods are shared on **[sotf-mods.com](https://sotf-mods.com/)**.

Everything in this skill was verified in the running game or in the SDK source unless marked *(unverified)*. The game and RedLoader have had no API-breaking updates since early 2025, so these facts are stable; re-check them after any game or loader update ([12](references/12-maintenance.md)).

## Golden rules

1. **Never invent an API.** Dump the type ([06](references/06-reverse-engineering.md)) or check it in the running game before calling it. Plausible names are often wrong (`LocalPlayer` is `TheForest.Utils.LocalPlayer`).
2. **Il2Cpp wrappers are not objects.** Compare by `GetInstanceID()`/`Pointer`, cast with `TryCast<T>()`, use `new X()` for structs, and expect stripped and inlined methods ([05](references/05-il2cpp-gotchas.md)).
3. **No scans per frame or on timers.** `FindObjectsOfType` costs ~135 ms. Hooks + cached lists + cheap distance gates ([08](references/08-performance.md)).
4. **Multiplayer is not optional.** Host-authoritative state, client requests, every peer renders visuals, Bolt prefab ids registered before clients load ([07](references/07-multiplayer.md)).
5. **Show, don't tell.** No HUD message spam; use the game's props, sounds, particles, icons and localization ([10](references/10-quality-and-design.md)).
6. **Test in the real game**, and only touch game instances you started. Never kill the user's game, never test on their saves, restore anything you change ([09](references/09-testing.md)).
7. **Nothing private ships.** No API keys, local paths, user names, emails or Steam names in code, docs, commits, dlls (`DebugType none`) or screenshots. The publish key lives in `SOTF_API_KEY` and is never printed.

## Workflow

### 1. Environment ([01](references/01-prerequisites.md))

- Game installed (`<GameDir>`), RedLoader 0.8.6 extracted into it, game started once so the 235 interop dlls exist in `<GameDir>/_RedLoader/Game`.
- .NET SDK 6+ (10 works), Git Bash on Windows, Python 3 for publishing.
- Optional: UnityExplorer_Sons 4.9.4 (runtime inspector), dnSpyEx / ilspycmd, the TypeDump tool in `scripts/`.
- Slow first start (~9 min) is Defender scanning the interop: add an exclusion.

### 2. Scaffold ([02](references/02-project-setup.md))

- Official template: `dotnet new install RedLoader.Templates@1.2.7`, `dotnet new sotfmod -n MyMod -g "<GameDir>" -o MyMod -c false` (remove the `$schema` line from `manifest.json`).
- Or copy [`templates/`](templates) (csproj, build targets, manifest, mod skeleton with save + tick + debug command, network event, README and changelog templates) and rename `MyMod`.
- Reference extra game dlls from `$(GameDir)\_RedLoader\Game` with `Private=false`. Never commit or ship interop dlls.
- `dotnet build` copies to `<GameDir>/Mods`; `-c Release` also writes `ReleaseBuild/MyMod.zip`; `-p:DisableCopyToGame=True` builds without touching the game.

### 3. Learn the SDK ([03](references/03-sdk-api.md))

- Lifecycle: constructor (flags, `HarmonyPatchAll = true`) → `OnInitializeMod` (config) → `OnSdkInitialized` (once; UI, sounds, items) → `OnGameStart` (every world load) → receivers (`IOnBeforeLoadSaveReceiver`, `IOnInWorldUpdateReceiver`...).
- Register items in `OnSdkInitialized` **and** `BeforeLoadSave`. On dedicated servers `OnSdkInitialized` never runs: use an idempotent `Setup()`.
- `IOnInWorldUpdateReceiver` stops while the inventory/book/menus are open; background logic goes in `GlobalEvents.OnUpdate`.
- Save data: `SonsSaveTools.Register(ICustomSaveable)` once. Clients load their own copy: skip `Load` for host-owned data when `BoltNetwork.isClient`.
- Config: `ConfigSystem.CreateFileCategory` + `CreateEntry`; settings UI with `SettingsRegistry.CreateSettings`.
- Debug commands: `[DebugCommand("name")]` on a **static** method `(string args)`.

### 4. Find the game APIs ([06](references/06-reverse-engineering.md))

- The interop has signatures only (bodies are native). Use TypeDump: `TypeDump <dll> TypeName`, `-f substr`, `-m substr`.
- `CallerCount(0)` on an interop method means a patch may never fire (inlined or called indirectly).
- Decompile SonsSdk/RedLoader (managed) with ilspycmd to see exactly what helpers do.
- Observe at runtime: UnityExplorer, logging postfixes, live probes.

### 5. Implement ([04](references/04-game-api-cookbook.md))

The cookbook has verified recipes for: player and inventory (without the 3D mat too), cloning and registering items, inventory/held/pickup models, crafting, custom blueprint structures (with the mandatory SDK crash pin), damage and power, FMOD sound, particles, ballistic throws, water/ground/grass queries, input, LinkUi prompts, SUI and runtime UI, materials and offscreen renders, localization, Vail AI, Kelvin/Virginia interactions, gardening, the cooking pot, and common item ids.

Harmony: static patch classes, `nameof()`, prefix/postfix only, filter by your ids first ([05](references/05-il2cpp-gotchas.md#harmony)).

To see a technique inside a complete, published mod, look it up in the example mods dictionary ([13](references/13-example-mods.md)): seven open-source mods, each with its files, techniques and the methods that implement them.

### 6. Make it fast and multiplayer-safe ([08](references/08-performance.md), [07](references/07-multiplayer.md))

- Learn about objects through hooks; one initial scan during loading; per-frame work only near the player.
- Custom packets with `Packets.NetEvent` ([`templates/Net.cs`](templates/Net.cs)); clients ask for state in `OnGameStart`, the host broadcasts on change. The host doesn't receive its own broadcasts; single player sends nothing.
- Custom networked objects: unique `BoltEntity._prefabId`, `EntityManager.RegisterPrefab` on every peer, registration also from a `PrefabDatabase.Find` prefix (clients receive entities while loading).
- Never `SetActive` a Bolt scene entity. Bolt instances live in `DontDestroyOnLoad`.
- Many-particle effects: send one event with a seed, simulate everywhere, apply gameplay on the owner only.

### 7. Test ([09](references/09-testing.md))

- `scripts/sotf-test.sh launch <testSlot>` → `wait` → `errors` / `shot` → `stop` (tagged instances only).
- Quick iterations without restarting: the live bridge (`scripts/live`), ~5 s per run.
- Automated checks: a test mod that logs `[test] PASS/FAIL` and quits.
- Drive the game: teleport, `QueueStateEvent` mouse input (focus the window first), `ScreenCapture` screenshots.
- Multiplayer: host + client every release; join a save that already has your objects.
- Restore the language PlayerPref, remove probes, close only your instances.

### 8. Package ([02](references/02-project-setup.md#release-packaging))

- Release build with `<DebugType>none</DebugType>` (otherwise the dll embeds your local pdb path).
- Zip extracts into `<GameDir>`: `Mods/MyMod.dll`, `Mods/MyMod/manifest.json`, data files. No pdb, no dependencies that ship with RedLoader.
- Manifest: SemVer `version`, `loaderVersion` `0.8.6`, `platform` `Universal` if it should load on dedicated servers.

### 9. Publish ([11](references/11-publishing.md))

- Update: `python scripts/publish-version.py <modId> <zip> <changelog.md>`.
- New mod: `python scripts/publish-new.py listing.json` (draft + preflight), then submit.
- About 4 uploads per day (429 + `Retry-After`); 401 = bad key. Player-language changelogs.
- Create or change listings only when the owner asked for it.

### 10. Maintain ([12](references/12-maintenance.md))

- Game or RedLoader update: let the interop regenerate, rebuild, re-dump, re-test patches.
- Never change released ids, save names or config keys; version your save data.
- Bug reports: ask for `Latest.log` (overwritten each start), mod list, SP/MP role, steps.
- Scan the repo for secrets and local paths before every push; keep line endings as they are.

## Quality bar (before every release)

- [ ] Works in single player, as host, and as client (client can use it, not just see it); a client joining a save with your objects is not kicked.
- [ ] Survives save → quit → load and save → menu → load; nothing duplicated or lost.
- [ ] No exceptions in `Latest.log` after a 10–15 minute session.
- [ ] No measurable idle frame cost; no periodic hitches.
- [ ] No HUD text spam; state shown in the world; vanilla icons, sounds and models.
- [ ] Every visible string localized (items, blueprint page titles), English fallback.
- [ ] SDK GC workarounds applied if you use `SetupObjectAsCraftingNode` or `ItemBuilder.AddInventoryItem`.
- [ ] Release zip layout correct, no pdb, no local paths in the dll.
- [ ] README (how it works in game, settings, languages, multiplayer, install) and player-facing changelog.
- [ ] Test leftovers removed from `Mods/`, `Scripts/`, the repo and the user's settings.

## Index

### References

| File | Contents |
|---|---|
| [01-prerequisites](references/01-prerequisites.md) | game facts, RedLoader install and layout, `_Redloader.cfg`, known loader issues, tools |
| [02-project-setup](references/02-project-setup.md) | template vs skill templates, build commands, type → assembly table, manifest fields, release zip, repo hygiene |
| [03-sdk-api](references/03-sdk-api.md) | SonsMod lifecycle, receivers, SdkEvents, logging, commands, paths, config, saving, command line, ItemTools, SoundTools, LocalizationTools, AssetLoaders, blueprints, SUI |
| [04-game-api-cookbook](references/04-game-api-cookbook.md) | verified gameplay recipes (player, inventory, items, crafting, structures, sound, particles, throws, world queries, input, LinkUi, UI, rendering, localization, AI, NPC interactions, gardening, cooking pot, ids) |
| [05-il2cpp-gotchas](references/05-il2cpp-gotchas.md) | wrappers, casts, delegates, coroutines, injected classes and GC bugs, Harmony, stripped/inlined methods, traps table, native crashes |
| [06-reverse-engineering](references/06-reverse-engineering.md) | TypeDump, dnSpyEx/ilspycmd, `CallerCount`, interop naming, UnityExplorer, probes, console commands, enumerable data |
| [07-multiplayer](references/07-multiplayer.md) | roles, host-authoritative design, `Packets` routing, deterministic visuals, Bolt events and prefabs, loading-time registration, scene entities, saves, dedicated servers |
| [08-performance](references/08-performance.md) | measured costs, rules, hook + list pattern, hot loops, measuring |
| [09-testing](references/09-testing.md) | safety rules, test loop, logs, test mods, live bridge, camera, input simulation, screenshots, multiplayer tests, release checklist |
| [10-quality-and-design](references/10-quality-and-design.md) | show don't tell, vanilla assets, names and localization, MP parity, settings, robustness, player docs |
| [11-publishing](references/11-publishing.md) | API key handling, pre-upload checklist, new listing vs update, listing fields, rate limits, changelog style, source repo |
| [12-maintenance](references/12-maintenance.md) | game/loader updates, versioning, bug reports, keeping repos clean, line endings, retiring a mod |
| [13-example-mods](references/13-example-mods.md) | seven open-source reference mods (items, structures, electricity, NPC AI, UI, water, networking, saves, bosses, vehicles): technique finder, files, technique tables linked to the exact methods, reusable lessons |

### Templates ([`templates/`](templates))

| File | Use |
|---|---|
| `MyMod.csproj`, `Directory.Build.targets` | project with common references, copy-to-game, release zip |
| `manifest.json` | manifest for RedLoader 0.8.6 |
| `MyMod.cs` | mod skeleton: idempotent setup, saveable, client load skip, throttled tick, debug command |
| `Net.cs` | host-authoritative `Packets.NetEvent` (hello / state / request) |
| `README.template.md`, `CHANGELOG.template.md` | player-facing docs |
| `gitignore.template` | rename to `.gitignore` |

### Scripts ([`scripts/`](scripts))

| File | Use |
|---|---|
| `sotf-test.sh` | launch / wait / log / errors / player / ours / stop / shot for tagged test instances |
| `winshot.ps1` | screenshot of the game window from outside |
| `TypeDump/` | dump types, members, fields and IL from interop or SDK dlls |
| `live/LiveBridge/`, `live/Live/` | dev-only hot-load bridge and the live script project (`run.sh`) |
| `publish-version.py` | upload a new version to sotf-mods.com |
| `publish-new.py`, `listing.example.json` | create (and submit) a new listing |
