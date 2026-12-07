# Combat Squad (`CombatSquad`)

A **Sons of the Forest** mod built with **RedLoader 0.8.6** and **SonsSdk** that lets you recruit up to **9 tactical combat soldiers** (`Alpha` – `India`) completely separate from vanilla Kelvin. Each soldier has a distinct face and tactical outfit/armor, customizable ranged weaponry, role-specific work tools, an interactive Command Panel (`K`), and host-authoritative multiplayer support.

> **Status**: Work In Progress (**`v0.3.1`**) — Spawning, save/load, tactical models, SUI Command Panel, ranged combat, door opening, and role specialties (building, gathering, cooking, hunting, healing) work in-game. **AI movement/pacing stabilization is currently under active research** (see [Current Status & Known Issues](#current-status--known-issues) and [RESEARCH_GUIDE.md](./RESEARCH_GUIDE.md)).

---

## Current Status & Known Issues

### What Works (`v0.3.1`)
- **In-World Recruitment**: Throw a lit **Flare** to summon an injured soldier nearby; walk up and hold **`E`** to help them join your squad (up to 9 soldiers, configurable 1–9).
- **Save & Reload Persistence**: Squad roster, callsigns, roles, orders, weapons, appearance indices, and world `UniqueId` bindings persist via `ICustomSaveable<SquadSaveData>`.
- **Distinct Tactical Soldiers**: Uses `PlayerRobby` (`VailActorTypeId.PlayerRobby`) with varied human faces, role-themed tactical outfits/armor, and vanilla Kelvin's notepad/shoulder-tap interaction stripped off recruited soldiers.
- **SUI Command Panel (`K` / hover `E`)**: Manage individual soldiers or issue squad-wide radio commands (`Rally All`, `All Follow`, `All Hold`, `All Attack`, `All Roles`, `All Stand`), switch roles/weapons, or dismiss soldiers without conflicting with vanilla `G` (Drop Body).
- **Ranged Combat & Ballistics FX**: Soldiers engage enemies with **Rifle**, **Shotgun**, **Compact Pistol**, **Crossbow**, or **Tactical Bow** using Line-of-Sight raycasts, `LineRenderer` tracers, muzzle flashes, FMOD gunshot/bow sounds, and blood impacts.
- **Door & Gate Traversal**: Automatically opens palisade gates (`DefensiveWallGateControl`), cabin doors (`DoorStructure`), bunker doors (`AutomatedDoorSystem`), and world doors (`DoorGeneric`), auto-closing squad-opened palisade gates once clear.
- **Multiplayer Safe**: Host-authoritative AI and saves (`!BoltNetwork.isClient`), with Bolt network packets syncing squad state, gunfire FX, and held item swaps to clients.

### Known Issues (Active Research)
- **Erratic AI Running & Leaving Base ("ADHD Movement")**: Even with A\* pathfinding (`AstarPath` / `ABPath`), arrival hysteresis, and `16m` base leashes in `v0.3.1`, soldiers still tend to pace/run around continuously and leave base instead of holding calmly in position.
  - **Primary Root Causes Identified**:
    1. `SquadPatches.cs` suppresses `VailActor.ChooseNextAction`, **but** native `VailActor.TickActorMovementServer`, `UpdatePathMove`, `UpdateAnimatorParamBlends`, and `Robby.ServerUpdate` still execute every frame (60–144 Hz) and fight the mod's 20 Hz (`0.05s`) movement updates.
    2. Returning a soldier from `Follow Me` back to `Role Auto` clears `HasAnchor = false`, disabling the `16m` base leash and outer palisade gate lock.
  - Read the full technical breakdown, file map, and next debugging steps in **[RESEARCH_GUIDE.md](./RESEARCH_GUIDE.md)**.

---

## Squad Roles & Equipment

| Role | Default Weapon | Dynamic Work Tool | Specialty |
| :--- | :--- | :--- | :--- |
| **Soldier** | Rifle | Rifle | General escort & long-range fire support (`26m` range). |
| **Guard** | Shotgun | Shotgun | Heavy TechArmor breach/defense & base perimeter security (`28m` range). |
| **Hunter** | Crossbow | Combat Knife (delivery) | Hunts wildlife & hostiles; hangs meat/fish on nearby Drying Racks. |
| **Builder** | Compact Pistol | Repair Tool | Auto-builds nearby blueprint ghosts & repairs damaged structures. |
| **Cook** | Compact Pistol | Cooking Pot / Torch | Tends campfires & racks, speeds curing, and heals/feeds nearby allies. |
| **Gatherer** | Tactical Bow | Modern Axe / Pickaxe | Forages sticks, small rocks, stones & bones into nearby camp storages. |
| **Medic** | Compact Pistol | Health Mix+ | Rushes to revive downed soldiers and heals nearby teammates & player. |

---

## Controls, Commands & Config

### Controls
- **Recruit**: Light a **Flare** and throw it (`Left Click`), then hold **`E`** on the injured soldier who responds.
- **Open Command Panel**: Press **`K`** anywhere, or look directly at a standing soldier (`4.5m`) and press **`E`**.
- **Close Panel**: Press **`K`**, **`Esc`**, or click **`Close [X]`**.

### In-Game Debug Commands (`F1` Console)
- `squad status` — Print current squad size, roles, orders, and actor states.
- `squad recruit [instant] [role]` — Spawn a soldier immediately for testing (e.g., `squad recruit instant guard`).
- `squad role <callsign|all> <role>` — Assign `soldier`, `guard`, `hunter`, `builder`, `cook`, `gatherer`, or `medic`.
- `squad order <callsign|all> <order>` — Set `auto`, `follow`, `guard`, `attack`, or `passive`.
- `squad weapon <callsign|all> <weapon>` — Equip `default`, `rifle`, `shotgun`, `pistol`, `crossbow`, or `bow`.
- `squad rally` — Rally all soldiers to your location.
- `squad dismiss [callsign|all]` — Dismiss one or all soldiers.
- `squad inspect` — Dump live `Robby` / `PlayerRobby` outfit, armor, and prefab diagnostics to `Latest.log`.

### Configuration (`UserData/CombatSquad.cfg`)
- `max_companions` (`1–9`, default `6`)
- `recruit_cooldown` (`5–300s`, default `30s`)
- `enable_gps` (`true` / `false`)
- `kelvin_combat` (`false` by default — keep vanilla Kelvin peaceful or enable combat)
- `combat_damage_mult` (`0.25–3.0`, default `1.0`)
- `auto_revive_seconds` (`3–120s`, default `15s`)
- `command_key` (default `K`; `G` auto-migrates to `K` to avoid Drop Body conflicts)
- `use_soldier_body` (`true` uses `PlayerRobby`, `false` uses `Robby`)

---

## Project Structure

```text
SOTF/
├── README.md                          # Project overview, status & usage
├── RESEARCH_GUIDE.md                  # Deep-dive root-cause report & debugging roadmap
├── NOTES.md                           # Verified IL2CPP game API notes (via TypeDump)
└── CombatSquad/
    ├── CombatSquad.csproj             # .NET 6 project targeting RedLoader 0.8.6 + SonsSdk
    ├── Directory.Build.targets        # Auto-deploys DLL & manifest to <GameDir>\Mods\
    ├── manifest.json                  # Mod metadata (v0.3.1)
    ├── CombatSquadMod.cs              # Entry point, update loops, save registration, CLI commands
    ├── Config/
    │   └── SquadConfig.cs             # MelonPreferences & SettingsRegistry UI
    ├── Data/
    │   ├── SquadEnums.cs              # Roles, Orders, RangedWeaponSpecs & tool mappings
    │   └── SquadSaveData.cs           # Persistent save schema (v2)
    ├── Core/
    │   ├── CompanionMember.cs         # Runtime actor wrapper, hand props & AI state
    │   ├── SquadManager.cs            # Pool capacity, spawning, restore & role/order orchestration
    │   ├── NavigationModule.cs        # A* (ABPath) waypoint steering, avoidance & hysteresis
    │   ├── DoorController.cs          # Gate, cabin door, bunker door & shutter opener
    │   ├── ProjectileFx.cs            # LineRenderer tracers, muzzle flash, FMOD gunfire & hit impacts
    │   ├── SoldierAppearance.cs       # Face, clothing, armor & weapon/tool prop scaling
    │   └── WorldCache.cs              # Cached blueprints, storages, racks, cookers & doors
    ├── Roles/
    │   ├── IRoleBehavior.cs           # Strategy interface
    │   ├── RoleBehaviors.cs           # 7 specialized role implementations
    │   └── CombatModule.cs            # Target scanning, LOS raycasts, ranged engagement & kiting
    ├── Network/
    │   └── SquadNet.cs                # Bolt Packets.NetEvent sync (squad, shot FX, held props)
    ├── Patches/
    │   └── SquadPatches.cs            # HarmonyX patches (pools, AI, Kelvin UI isolation, caches)
    └── UI/
        └── SquadCommandUi.cs          # SUI Command Panel & hover prompt
```

---

## Prerequisites & Building From Source

1. Install **Sons of the Forest** with **RedLoader 0.8.6** and launch the game once so RedLoader generates the IL2CPP interop assemblies in `<GameDir>\_Redloader\Game\`.
2. Install **.NET SDK** (`.NET 6` or `.NET 8`, e.g., `dotnet build` CLI — no Visual Studio required).
3. If your game is installed outside the default Steam path, pass `-p:GameDir="..."` to MSBuild:

```powershell
# Debug build + auto-copy to <GameDir>\Mods\ (ensure game is closed)
dotnet build CombatSquad/CombatSquad.csproj -c Debug

# Build without copying to game folder (safe while SonsOfTheForest.exe is running)
dotnet build CombatSquad/CombatSquad.csproj -c Debug -p:DisableCopyToGame=True

# Release build + packaged ReleaseBuild\CombatSquad.zip
dotnet build CombatSquad/CombatSquad.csproj -c Release
```

---

## Further Reading
- **[RESEARCH_GUIDE.md](./RESEARCH_GUIDE.md)** — Full architecture breakdown, `VailActor`/`Robby` locomotion conflict analysis, and step-by-step debugging plan.
- **[NOTES.md](./NOTES.md)** — Verified `TypeDump` and runtime class/method notes across `Sons.Ai.Vail.dll`, `Sons.dll`, `Sons.Construction.dll`, and `AstarPathfindingProject.dll`.
