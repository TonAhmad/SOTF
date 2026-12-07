# Combat Squad (`CombatSquad`) — Technical Summary, Root-Cause Report & Research Guide

> **Current Version**: `0.3.1`  
> **Target Stack**: Sons of the Forest (Unity IL2CPP) · RedLoader `0.8.6` · SonsSdk · HarmonyX · Bolt Networking  
> **Build Toolchain**: `.NET 8.0.428` SDK targeting `net6` (`dotnet build`, no Visual Studio)

---

## 1. Executive Summary & Current Status

**Combat Squad** is a RedLoader mod that lets the player recruit up to **9 tactical combat companions** (`Alpha` through `India`) separate from vanilla Kelvin. Soldiers spawn using the `PlayerRobby` prefab (`VailActorTypeId.PlayerRobby = 100`) with varied faces, tactical outfits, armor, held firearms/bows, and 7 assignable roles (`Soldier`, `Guard`, `Hunter`, `Builder`, `Cook`, `Gatherer`, `Medic`).

### What Works Today (`v0.3.1`)
- **Spawning & Save Persistence**: Flare-throwing recruitment (`FlareWeaponController.FireWeapon`), `[squad recruit]` command, save/reload via `ICustomSaveable<SquadSaveData>` (with `UniqueId` re-resolution). *(Note: if the player spawns a brand new companion after dismissing old ones and loads an older save whose actor no longer exists in `WorldSim`, `SquadManager` prunes unresolved records after a 60s timeout as seen in `Latest.log`.)*
- **Appearance & Prop Rendering**: `PlayerRaceSystem`, `PlayerClothingSystem`, `PlayerArmourSystem`, and bounds-calibrated held `ItemRenderable` weapons/tools (ranged weapons + role tools).
- **Kelvin Separation**: Vanilla `[notepad] [E]` shoulder-tap UI and `Robby` interaction hooks are blocked on recruited soldiers (`SquadPatches.cs`).
- **Command Panel UI (`K` / hover `E`)**: `SUI` Command Panel opens cleanly without conflicting with vanilla `G` (Drop Body), handles roster selection, role/order/weapon switching, squad-wide radio commands, and dismissal.
- **Ranged Combat, Building & Doors**: Soldiers visually fire tracers/bolts with FMOD gunfire/bow sounds (`ProjectileFx`), apply damage & blood impacts, build nearby blueprints, and open doors/gates (`DoorController`).

### What Is Still Broken (Active Research Problem)
- **Erratic "ADHD" Running & Base-Leaving**: Despite `v0.3.1` lowering animator `Speed` to `0.30f`, adding arrival hysteresis (`IsHoldingAtGoal`), raycasting wall-safe formation spots, filtering enemy targets by Line-of-Sight, and restricting outer palisade gates on anchored soldiers, **soldiers still run around continuously instead of staying calmly in base or standing still at a post**.

---

## 2. Version-by-Version Evolution (What Happened So Far)

| Version | Goal & Major Changes | What Worked / Broke |
| :--- | :--- | :--- |
| **v0.1.0** | Initial mod scaffold, `VailActorTypeId.Robby` pool expansion (`maxActive >= 10`), flare recruitment, `ICustomSaveable` save persistence, basic melee defense. | Save/load and multi-companion spawning worked; looked identical to Kelvin. |
| **v0.2.0** | Switched spawns to `PlayerRobby` (8 human faces, tactical clothing, armor), added 7 Roles + Strategy pattern (`IRoleBehavior`), attempted Tactipad UI via `RobbyWorldUi`. | Tactical soldier appearance looked right, **but**: `G` conflicted with dropping cannibal bodies, `PlayerArmourSystem` crashed on null renderables (`CS/ArgumentException`), Tactipad hijack broke/stalled on `PlayerRobby`, and melee weapon meshes rendered at wrong scale. |
| **v0.2.1** | Moved command key `G -> K`, guarded `CanOpenCommandUi()` against carrying bodies/mid-actions, replaced Tactipad hijack with `SUI`, added `ApplyArmourSafe`, fixed `SetRightHandHeld` NRE, added bounds-based weapon scaling (`FitLoadedWeaponRoutine`). | Fixed `G` drop bug, fixed armor crash, weapon rendering improved, **but** `SUI` panel rendered squished/unclickable because of `SUI 0.8.6` `OnEnable` input lock and `VerticalLayoutGroup` ignoring `RectTransform.Height`. |
| **v0.2.2 – v0.2.3** | Applied inactive-holder pattern for SUI panel registration, replaced `.Height()` with `.PHeight()/.MHeight()` + `"EE"` button rows, `TextObject.raycastTarget = false`, and blocked `Robby` shoulder-tap / Kelvin notepad hooks on squad soldiers. | Command panel became clean and fully clickable; Kelvin notepad removed; melee combat worked **but** soldiers got stuck on log piles/walls/doors and Robby's `Attack` bool played a kick animation from range. |
| **v0.3.0** | Switched from melee to **ranged-only combat** (`Rifle`, `Shotgun`, `Pistol`, `Crossbow`, `TacticalBow` + `ProjectileFx` tracers/muzzle flash/FMOD), added `AstarPath`/`ABPath` pathfinding (`NavigationModule`), added `DoorController` (gates, cabin doors, bunker doors), and dynamic role tool swapping (`RepairTool`, `CookingPot`, `ModernAxe`, `Pickaxe`, `HealthMixPlus`, `CombatKnife`). | Soldiers built structures, fought and defeated enemies at range, and opened doors **but** ran around non-stop ("like ADHD") and wandered out of base through gates they could now open. |
| **v0.3.1** | Lowered walk `Speed` (`0.55 -> 0.30`), added `2.8m` arrival hysteresis (`IsHoldingAtGoal`), added `16m` base leash & LOS target filtering, wall-raycasted `GetFormationSpot` / `PickSafeSubGoal`, cooldown-gated kiting, and blocked `DefensiveWallGateControl` opening when `IsBaseAnchored == true`. | **Symptom persisted**: soldiers still ran around constantly and did not reliably stay inside base. |

---

## 3. Deep Root-Cause Analysis: Why the AI Still Runs Around & Leaves Base

Investigation of `CombatSquad` source alongside `TypeDump` outputs from `Sons.Ai.Vail.dll` and `Sons.dll` reveals **five interacting architectural root causes**:

### Root Cause 1: Native `VailActor` & `Robby` Locomotion Fights `CombatSquad` Every Frame (60–144 Hz vs. 20 Hz)
- `CombatSquadMod.OnTick()` runs `SquadManager.FastTick()` only once every **`0.05s` (20 Hz)** (`CombatSquadMod.cs` L17, L92-L97).
- Meanwhile, Unity runs `VailActor.Tick`, `VailActor.TickActorMovementServer(float)`, `VailActor.UpdatePathMove()`, `VailActor.UpdateAnimatorParamBlends(float)`, `VailActor.SetPathGoalRotation()`, `Robby.Update()`, and `Robby.ServerUpdate()` **every frame**.
- **`SquadPatches.cs` only prefixes `VailActor.ChooseNextAction` (L37-L50).** It does **NOT** stop `VailActor.TickActorMovementServer`, `UpdatePathMove`, `UpdateAnimatorParamBlends`, or `Robby.ServerUpdate` / `Robby.UpdateAnimationVars`.
- **Result**: Whenever `VailActor` still has an internal movement target (`_hasMoveToTarget`), an active path (`_hasPath`), a `Robby` order/follow state, or native animator blending, the game engine overwrites `"Speed"`, `_goalRotation`, and movement between our 20 Hz mod ticks.

### Root Cause 2: `SetModControlled(true)` Only Interrupts Once (One-Shot Leak)
- In `CompanionMember.cs` (L143-L162), `InterruptCurrentAction(...)` and `ClearActiveAction()` are only executed **once** when `IsModControlled` flips from `false` to `true`:
  ```csharp
  if (active == IsModControlled && LastControlledPointer == LiveActor.Pointer) return;
  ```
- Whenever the player changes a role or order (`SetMemberRole` L536, `SetMemberOrder` L568), `SquadManager` calls `m.SetModControlled(false)` — and also whenever a native event, `Robby.ServerUpdate()`, or `VailActor` transition starts a movement state on `PlayerRobby`, `ChooseNextAction` returns `false`, **yet `VailActor`'s movement/pathing pipeline (`_hasPath`, `_activeNavMeshPath`, `_hasMoveToTarget`, `_moveToTarget`) is never cleared via `ClearPath()` / `HoldAtTarget()`**.
- Worse, in `NavigationModule.cs`, `CombatSquad` runs a **separate parallel `ABPath` system** instead of clearing or owning `VailActor`'s native `_seeker` / `_activeNavMeshPath`.

### Root Cause 3: Clicking `Role Auto` After `Follow Me` Permanently Breaks Base Anchoring
- Look at `Latest.log` from the live `v0.3.1` test session:
  ```text
  [15:39:51.365] [CombatSquad] UI: Assign Role -> Builder for UID=150379
  [15:40:11.433] [CombatSquad] UI: Set Order -> Follow for UID=150379
  [15:40:50.690] [CombatSquad] UI: Set Order -> Auto for UID=150379
  ```
- Now look at `SquadManager.SetMemberOrder` (`SquadManager.cs` L557-L561):
  ```csharp
  else if (order == SquadOrder.Follow || order == SquadOrder.Auto)
  {
      m.Record.HasAnchor = false;
  }
  ```
- **What happened in-game**: Assigning `Builder` set `HasAnchor = true`, clicking `Follow` wiped `HasAnchor = false`, and returning to `Role Auto` **did not restore any base anchor**.
- Because `CompanionMember.IsBaseAnchored` checks `Record.HasAnchor` (`CompanionMember.cs` L53-L56), `IsBaseAnchored` became **`false` forever**, which immediately disabled:
  1. The `16m` base leash in `CombatModule.AcquireTarget`,
  2. The `allowOuterGates = false` gate lock in `DoorController.TryOpenNearbyDoors`, and
  3. Base-post holding (`EscortOrHold` fell back to chasing the player around with `Follow` radius).
- Similarly, roles like `Soldier`, `Hunter`, and `Medic` never get `HasAnchor = true` on role assignment (`SquadManager.SetMemberRole` L524), so they always run after the player and open outer gates.

### Root Cause 4: Direct `anim.SetFloat("Speed", ...)` Bypasses `VailActor` Locomotion Tuning
- In vanilla `VailActor`, movement speed is driven by `MoveStateSettings`, `_moveSpeedLite`, `SetAnimatorMovementSpeed(SpeedRangeSet, float)`, `HoldAtTarget()`, and `PreControllerMove(...)` — plus root-motion curves baked into the Animator clips.
- Setting `"Speed"` manually to `0.30f` or `0.88f` every 50ms can mismatch the `PlayerRobby` Animator controller's blend tree thresholds (where `0.30f` may still cross-fade into a jog/run state, or `UpdateAnimatorParamBlends` fights our float).
- Also note: `Builder` has no fallback idle state at base other than `EscortOrHold` when no damaged builds/blueprints exist (`RoleBehaviors.cs` L375), `Gatherer` loops continuously between storage and sub-goals (`10s` cooldown is short and immediately sends them back to `EscortOrHold` following the player around camp!), and `Cook`/`Hunter` share similar fallbacks.

### Root Cause 5: Movement Target Drift During `Follow` / Escort
- Even with `ResumeDistancePadding = 2.80f`, every time the player walks >5m (e.g., crafting or moving from storage to walls inside base), `spot` moves with the player, breaking `IsHoldingAtGoal` and starting a new multi-second `ABPath` walk cycle across camp — compounded by `SquadManager` formation slots and `Gatherer` sub-goals regenerating inside `FastTick`.

---

## 4. Complete File & Folder Reference

### A. Workspace Structure (`c:\Users\nurha\coding\SOTF\`)

| Path | Purpose | Key Types / Symbols |
| :--- | :--- | :--- |
| `CombatSquad\CombatSquad.csproj` | `.NET 6` SDK-style project referencing RedLoader, SonsSdk, `0Harmony`, IL2CPP game DLLs (`Sons`, `Sons.Ai.Vail`, `Sons.Construction`, `AstarPathfindingProject`, `PackageTools`, `Drawing`, `BulletBallistics`, etc.). | `<Private>false</Private>` references |
| `CombatSquad\Directory.Build.targets` | MSBuild auto-deploy target copying `CombatSquad.dll` & `manifest.json` to `<GameDir>\Mods\` (unless `-p:DisableCopyToGame=True`), plus zip packaging on `Release`. | `CopyToGame`, `CreateReleaseZip` |
| `CombatSquad\manifest.json` | RedLoader mod manifest (`id: CombatSquad`, `version: 0.3.1`, `loaderVersion: 0.8.6`). | Metadata JSON |
| `CombatSquad\CombatSquadMod.cs` | Entry point `SonsMod`, registers `SquadConfig`, `SonsSaveTools`, `Packets`, ticks UI & `ProjectileFx` every frame (`OnUpdate`), runs `FastTick` (20Hz) and `SlowTick` (2Hz), registers `[DebugCommand("squad")]`. | `CombatSquadMod`, `OnTick`, `Command` |
| `CombatSquad\Config\SquadConfig.cs` | RedLoader `MelonPreferences` / `SettingsRegistry` options (`CombatSquad.cfg`): `MaxCompanions`, `RecruitCooldownSeconds`, `EnableGpsMarkers`, `IncludeVanillaKelvinInCombat`, `CombatDamageMultiplier`, `AutoReviveSeconds`, `CommandKeyName`, `UseSoldierBody`. | `SquadConfig` |
| `CombatSquad\Data\SquadEnums.cs` | `SquadRole`, `SquadOrder`, `WeaponStyle` (`Rifle`, `Shotgun`, `Pistol`, `Crossbow`, `TacticalBow`), `RoleProfile`, `RangedWeaponSpec`, `SquadRoleInfo` (weapon specs & work tool IDs). | `SquadRoleInfo` |
| `CombatSquad\Data\SquadSaveData.cs` | JSON save schema (`Version = 2`) storing each companion's `UniqueId`, `Callsign`, `Role`, `Order`, `Weapon`, `HasAnchor`/`AnchorX/Y/Z`, `RaceIndex`, `OutfitIndex`, `IsPendingRescue`. | `CompanionRecord`, `SquadSaveData` |
| `CombatSquad\Core\CompanionMember.cs` | Runtime wrapper binding `CompanionRecord` <-> `WorldSimActor` <-> `VailActor` <-> `Robby`, pointer-based `IsModControlled`, `EnsureHandItem`, `IsBaseAnchored`, navigation & kiting state. | `CompanionMember` |
| `CombatSquad\Core\SquadManager.cs` | Central orchestrator: spawning (`PlayerRobby`), pool capacity (`maxActive >= 10`), save restore, `FastTick`/`SlowTick`, role/order/weapon mutations, dismissal, live inspect debug dump. | `SquadManager` |
| `CombatSquad\Core\NavigationModule.cs` | Custom A* `ABPath` waypoint follower, raycast obstacle avoidance, squad separation, arrival hysteresis, and stuck handling. *(Key suspect area for tuning/replacing with native `VailActor` locomotion.)* | `NavigationModule.NavigateToward` |
| `CombatSquad\Core\DoorController.cs` | Opens `DefensiveWallGateControl`, `DoorStructure`, `AutomatedDoorSystem`, `DoorGeneric`, `ShutterControl`, and physics `HingeJoint` doors; auto-closes squad-opened palisade gates after 4.5s. | `DoorController` |
| `CombatSquad\Core\ProjectileFx.cs` | Caches weapon `LineRenderer` materials, `MuzzleFlash` prefabs, and FMOD `_gunShotAudioEvent`; animates visible projectile tracers and schedules impact damage + blood splatter. | `ProjectileFx` |
| `CombatSquad\Core\SoldierAppearance.cs` | Applies `PlayerRaceSystem`, `PlayerClothingSystem`, `PlayerArmourSystem`, mounts & auto-scales held `ItemRenderable` weapons/tools (`CombatSquad_Weapon`), computes muzzle world position. | `SoldierAppearance` |
| `CombatSquad\Core\WorldCache.cs` | Hook-populated + delayed-scanned caches of `StructureCraftingNode`, `StructureStorage`, `DryingRackScrewStructure`, `CookingSurface`, `ScrewStructureDestruction`, and all door/gate components. | `WorldCache` |
| `CombatSquad\Roles\IRoleBehavior.cs` | Strategy interface (`SquadRole Role`, `bool Tick(CompanionMember, float dt)`). | `IRoleBehavior` |
| `CombatSquad\Roles\RoleBehaviors.cs` | Concrete behavior classes for all 7 roles + shared `RoleHelpers` (`EscortOrHold`, `HandleOrderOverride`, `GetFormationSpot`, `PickSafeSubGoal`). | `RoleBehaviorFactory`, `*RoleBehavior` |
| `CombatSquad\Roles\CombatModule.cs` | Target acquisition (`AcquireTarget`), LOS raycasting (`HasClearLineOfSight`), ranged engagement & kiting (`TickRangedCombat`), downed auto-revive, off-camera catch-up teleport. | `CombatModule` |
| `CombatSquad\Network\SquadNet.cs` | Bolt `Packets.NetEvent` (`"CombatSquad_Net"`) with 11 message kinds (`Hello`, `RequestRecruit`, `SquadSync`, `Feedback`, `SetRole`, `SetOrder`, `SquadCommand`, `SetWeapon`, `DismissMember`, `ShotFx`, `HandItemSync`). | `SquadNet` |
| `CombatSquad\Patches\SquadPatches.cs` | HarmonyX patches for pool limits, `VailActor.ChooseNextAction`, `IsValidStimuli`, `FlareWeaponController.FireWeapon`, `Robby` help-up/notepad blocking, and `WorldCache` registration. | `Patch*` |
| `CombatSquad\UI\SquadCommandUi.cs` | `SUI` Command Panel toggled by `K` or looking at a soldier (`E`), plus `LinkUiElement` hover prompt. | `SquadCommandUi` |
| `NOTES.md` | Verified game API cheat sheet from `TypeDump` and live `squad inspect` logs. | Engine API notes |
| `.agents\skills\sotf-mods\` | Installed SotF modding skill (`SKILL.md`, `references/`, `templates/`, `scripts\TypeDump\`). | Reference & `TypeDump.dll` |

### B. External / Game & Toolchain Paths

| Path | Description |
| :--- | :--- |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\` | `<GameDir>` root. |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\Mods\CombatSquad.dll` | Live deployed mod DLL. |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\Mods\CombatSquad\manifest.json` | Deployed RedLoader manifest. |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\UserData\CombatSquad.cfg` | Saved user config (`CommandKeyName`, `MaxCompanions`, etc.). |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\_Redloader\Latest.log` | Live mod runtime log & exceptions. |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\_Redloader\Game\` | 235 IL2CPP interop assemblies (`Sons.dll`, `Sons.Ai.Vail.dll`, `Sons.Construction.dll`, `AstarPathfindingProject.dll`, etc.). |
| `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\_Redloader\net6\` | RedLoader & SonsSdk managed assemblies (`RedLoader.dll`, `SonsSdk.dll`, `0Harmony.dll`). |
| `C:\Users\nurha\.dotnet\dotnet.exe` | Installed `.NET 8.0.428` CLI executable. |
| `c:\Users\nurha\coding\SOTF\.agents\skills\sotf-mods\scripts\TypeDump\bin\Release\net6.0\TypeDump.dll` | Built IL2CPP assembly type/IL inspector tool. |

---

## 5. Runtime Architecture Diagram

```text
CombatSquadMod.OnTick() [Every Frame]
  ├── SquadCommandUi.Tick()          ── K / E SUI Command Panel & LinkUi prompt
  ├── ProjectileFx.Tick(dt)          ── Bullet/bolt LineRenderer tracers + timed hits
  ├── FastTick(0.05s) [Host Only]
  │     └── For each CompanionMember:
  │           ├── CombatModule.TickDownedRecovery()
  │           ├── RoleBehaviorFactory.Get(Role).Tick()
  │           │     ├── RoleHelpers.HandleOrderOverride()
  │           │     ├── CombatModule.AcquireTarget() -> TickRangedCombat()
  │           │     ├── Dynamic Tool Swap (member.EnsureHandItem)
  │           │     └── NavigationModule.NavigateToward() -> DoorController.TryOpenNearbyDoors()
  │           └── member.SetModControlled(true/false)
  └── SlowTick(0.50s) [Host Only]
        ├── member.TryResolve() / prune permanently dead
        ├── WorldCache.RefreshDoorsIfNeeded()
        └── DoorController.TickAutoCloseGates()

Parallel Native Engine Loop [Every Frame - UNPATCHED MOVEMENT]
  ├── VailActor.Tick() -> TickActorMovementServer() -> UpdatePathMove() -> UpdateAnimatorParamBlends()
  └── Robby.Update() / ServerUpdate() -> UpdateAnimationVars()
        ▲ Competes with CombatSquad's 20 Hz updates!
```

---

## 6. Verified Game APIs & Mandatory IL2CPP / MP Rules

1. **Verified `VailActor` & `Robby` Internals Worth Inspecting Next**:
   - `VailActor` (`Sons.Ai.Vail.dll`): `Tick(float, float, bool, int)`, `TickActorMovementServer(float)`, `UpdatePathMove()`, `ClearPath()`, `HoldAtTarget()`, `SetupMoveToWorld(MoveToParams, Vector3)`, `SetupMoveToTarget(MoveToParams, Transform, bool)`, `SetAnimatorMovementSpeed(SpeedRangeSet, float)`, `UpdateAnimatorParamBlends(float)`, `GetAnimatorStateString(ref string, ref float, bool)`, `_hasPath`, `_hasMoveToTarget`, `_moveState`, `_defaultMoveSettings`.
   - `Robby` (`Sons.dll`): `ServerUpdate()`, `UpdateAnimationVars()`, `StartMaintainOrder(RobbyMaintainOrder, Vector3)`, `UpdateMaintainOrder(RunningRobbyOrder, bool)`.
2. **Mandatory Modding Constraints**:
   - **Never guess APIs**: verify every member in `_Redloader\Game\` with `TypeDump` or `ilspycmd`.
   - **IL2CPP Safety**: compare Unity/IL2CPP objects by `UniqueId`, `GetInstanceID()`, or `.Pointer` (never wrapper `==`); cast interfaces with `TryCast<T>()`; no custom `MonoBehaviour` / `ClassInjector`; never `SetActive(false)` on Bolt entities.
   - **Multiplayer Authority**: All AI, spawning, pathing, damage, and saves run only when `!BoltNetwork.isClient`; sync visuals/FX (`ShotFx`, `HandItemSync`, `SquadSync`) over `SquadNet`.

---

## 7. Next Research & Debugging Roadmap

To solve the erratic AI movement permanently rather than layering workarounds, follow these steps in order:

### Step 1: Instrument Live AI State (`[squad debug]` Command)
Add a temporary `[squad debug <callsign>]` readout (logging once per second for 10 seconds to `Latest.log`) printing:
- Native engine flags: `actor._hasPath`, `actor._hasMoveToTarget`, `actor._moveState`, `actor.GetAnimatorSpeed`, `actor.GetAnimatorStateString(out string tag, out float normTime, true)`
- Animator params: `anim.GetFloat("Speed")`, `anim.GetBool("PointAtEnemies")`, `anim.GetBool("PushDoor")`
- Mod flags: `member.IsModControlled`, `member.IsBaseAnchored`, `member.Record.HasAnchor`, `member.Record.Order`, `member.IsHoldingAtGoal`, `member.CombatTarget != null`, distance to `PathGoal` and `AnchorOrCurrentPos`.

This immediately proves whether the running is caused by **vanilla `VailActor`/`Robby` overwriting movement between ticks**, **Animator blend-tree values**, or **mod target churn**.

### Step 2: Inspect Native `VailActor` & `Robby` Movement IL
Run `TypeDump` (`-il`) or `ilspycmd` on the exact game methods that control `Robby` / `VailActor` locomotion and idle behavior:

```powershell
$td = "c:\Users\nurha\coding\SOTF\.agents\skills\sotf-mods\scripts\TypeDump\bin\Release\net6.0\TypeDump.dll"
$g  = "C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\_Redloader\Game"
$dn = "$env:USERPROFILE\.dotnet\dotnet.exe"

& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.TickActorMovementServer"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.UpdatePathMove"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.HoldAtTarget"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.SetAnimatorMovementSpeed"
& $dn $td "$g\Sons.dll"         -il "Robby.ServerUpdate"
```

### Step 3: Pick One Clean Locomotion Architecture (Don't Mix Both!)
Currently the mod half-uses `VailActor` (`TickActorMovementServer` runs natively) and half-overrides it (`NavigationModule` writes `anim.SetFloat("Speed", ...)` at 20 Hz). Pick **one** clean model:
- **Option A — True Movement Ownership (Full Prefix Takeover)**:
  - Harmony-`Prefix` `VailActor.TickActorMovementServer`, `VailActor.UpdatePathMove`, `VailActor.UpdateAnimatorParamBlends`, and `Robby.ServerUpdate` whenever `SquadManager.IsActorModControlled(__instance.Pointer)` is true (always calling `actor.ClearPath()` once on takeover).
  - Run `FastTick` / locomotion at **full `OnUpdate` frame rate** (keep only target scanning at 2–5 Hz) and inspect `PlayerRobby`'s Animator float thresholds (`0.0f` = idle, test `0.15f–0.25f` for slow walk).
- **Option B — Native `VailActor` Movement APIs**:
  - Instead of creating a parallel `ABPath` and manually poking `"Speed"`, drive movement exclusively through `VailActor.SetupMoveToWorld(moveToParams, goal)` + `VailActor.HoldAtTarget()` when arrived, letting `VailActor`'s built-in root-motion & Animator speed controller handle walking, turning, and stopping natively.

### Step 4: Fix Base Anchoring UX
- Separate `BaseAnchor` from `Order`: add a `"Set Base Here"` button in [SquadCommandUi.cs](file:///c:/Users/nurha/coding/SOTF/CombatSquad/UI/SquadCommandUi.cs) and **do not wipe `HasAnchor`** when switching back to `SquadOrder.Auto` (`SquadManager.cs` L557).
- Add an explicit `"Base Mode (Stay Inside Base)"` toggle per soldier or squad-wide so soldiers remember where your base is even after temporarily ordering `Follow Me`.

### Useful CLI Snippets

```powershell
# Build & auto-deploy Debug + Release (ensure SonsOfTheForest.exe is closed first)
& "$env:USERPROFILE\.dotnet\dotnet.exe" build "c:\Users\nurha\coding\SOTF\CombatSquad\CombatSquad.csproj" -c Debug

# Build without copying to GameDir while game is open
& "$env:USERPROFILE\.dotnet\dotnet.exe" build "c:\Users\nurha\coding\SOTF\CombatSquad\CombatSquad.csproj" -c Debug -p:DisableCopyToGame=True

# Tail CombatSquad logs from Latest.log
Select-String -Path "C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\_Redloader\Latest.log" -Pattern "CombatSquad|Exception|Error" | Select-Object -Last 60
```
