# CombatSquad v0.3.2 — Exact AI Locomotion & Base-Anchoring Fix Spec (Antigravity Brief)

> **Repo**: `c:\Users\nurha\coding\SOTF\CombatSquad` (inspected directly from `SOTF-main.zip`)  
> **Reference Proven Pattern**: `ChoqueCastroLD/sotf-captives` (`13-example-mods.md`)  
> **Build Command**: `& "$env:USERPROFILE\.dotnet\dotnet.exe" build "c:\Users\nurha\coding\SOTF\CombatSquad\CombatSquad.csproj" -c Debug`

---

## 1. Exact Verified Bugs Found in Your Codebase

| # | File & Exact Lines | Verified Bug in Current Code | Exact Fix |
| :--- | :--- | :--- | :--- |
| 1 | `CombatSquadMod.cs` L17, L95–100; `SquadPatches.cs` L39–52, L98–146 | `FastTick` runs at 20 Hz (`0.05s`) while native `VailActor` (`TickActorMovementServer`, `UpdatePathMove`, `UpdateAnimatorParamBlends`) and `Robby` (`ServerUpdate`, `UpdateAnimationVars`) run every frame (60–144 Hz) and overwrite `"Speed"`, `_goalRotation`, and path movement. *(By contrast, `sotf-captives` drives locomotion every frame via `OnWorldUpdatedCallback`.)* | Verify `[CallerCount]` > 0 via `TypeDump`, prefix the native movement/animator methods in `SquadPatches.cs`, and split `OnTick()` into **every-frame `LocomotionTick(Time.deltaTime)`** + **5 Hz `AiDecisionTick(dt)`**. |
| 2 | `CompanionMember.cs` L195–215; `SquadManager.cs` L443, L537, L568–571 | `SetModControlled(true)` never calls `LiveActor.ClearPath()` or `LiveActor.HoldAtTarget()`. Worse, `SetMemberRole` (L537) and `SetMemberOrder` (L570) call `m.SetModControlled(false)`, handing the soldier back to vanilla `Robby` AI! Also `HandleRecruitRequest` (L443) never calls `sim.RemoveActorFromFamily(spawnedWs)`. | Keep recruited soldiers permanently mod-controlled (release only on death/dismissal/pending-rescue); call `ClearPath()` + `HoldAtTarget()` on takeover and in a 5 Hz `EnforceNativeSilence()` guard; call `sim.RemoveActorFromFamily(spawnedWs)` on spawn. |
| 3 | `SquadManager.cs` L449–460, L528–535, L563–566, L614–617 | `SetMemberOrder` (L563–566) and `ExecuteSquadOrder` (L614–617) explicitly set `m.Record.HasAnchor = false` on `Follow` and `Auto`, permanently disabling `IsBaseAnchored`, the 16m leash, and the outer-gate lock. `HandleRecruitRequest` never sets an initial anchor. | Add `StayInBase` bool to `CompanionRecord` (`Version = 3`, backward-compatible with `Version = 2`), set `HasAnchor = true` at spawn, **never wipe `HasAnchor`** on `Follow`/`Auto`, and add **"Set Base Here"** + **"Base Mode: ON/OFF"** to `SquadCommandUi.cs` & `SquadNet.cs`. |
| 4 | `RoleBehaviors.cs` L122, L230 | `EscortOrHold` (L122) and `GuardHere` (L230) call `GetFormationSpot(...)` (15 raycasts) on every tick. Any moving actor/prop clipping a ray causes `post` to jump up to `4.8m`, breaking `IsHoldingAtGoal` (`NavigationModule.cs` L40) and restarting a walk. | Cache `CachedPostSpot` / `CachedPostAnchor` on `CompanionMember` and only recompute when `AnchorPos` changes (or when the leader moves >`5.0m` in `Follow`). |
| 5 | `RoleBehaviors.cs` L409, L434, L576, L595–602 | `Gatherer` (L595–602) clears `IsHoldingAtGoal = false` after depositing and immediately routes to `EscortOrHold` for 10s before walking back to `WorkSubGoal` — an infinite pacing loop. Also `Builder` (L409, L434) and `Gatherer` (L576) scan `24f`, exceeding the `16f` base leash. | Clamp role scan radii to `15f` when `member.IsBaseAnchored`. During `RoleCooldownUntil` (bump to `20–30s`), hold calmly in `IdleAtPost` at station/anchor instead of pacing to `EscortOrHold`. |
| 6 | `NavigationModule.cs` L9, L14–15, L96–101, L116, L260, L302–352 | `HasObstacleRay` (L260) uses mask `~0` (hits foliage/grass/bushes), causing constant ±38°/±75° swerving; `HandleStuckRecovery` (L302) fires after `1.60s` (`0.45m` threshold) triggering ±60° detours and `actor.CheckAutoJump()` (random hopping); raw `anim.SetFloat("Speed", 0.30f)` has zero damping and may sit in `PlayerRobby`'s jog band. | Damp `CurrentAnimSpeed` every frame (`Mathf.MoveTowards`, snap to `0f` below `0.02f`), add configurable `WalkAnimSpeed` (`0.18f`) & `JogAnimSpeed` (`0.55f`) in `SquadConfig.cs`, raise `StuckCheckInterval` to `3.0f` (matching `Captives`), disable `CheckAutoJump()` when `!run`, and ignore non-solid/foliage layers in `HasObstacleRay`. |

---

## 2. Phase 0 — Mandatory `TypeDump` Verification Before Patching

Run these commands first to confirm `[CallerCount]` > 0 and exact parameter lists on your local interop DLLs (if any method shows `CallerCount(0)`, inspect and patch its caller instead):

```powershell
$td = "c:\Users\nurha\coding\SOTF\.agents\skills\sotf-mods\scripts\TypeDump\bin\Release\net6.0\TypeDump.dll"
$g  = "C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\_Redloader\Game"
$dn = "$env:USERPROFILE\.dotnet\dotnet.exe"

& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.TickActorMovementServer"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.UpdatePathMove"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.UpdateAnimatorParamBlends"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.HoldAtTarget"
& $dn $td "$g\Sons.Ai.Vail.dll" -il "VailActor.ClearPath"
& $dn $td "$g\Sons.dll"         -il "Robby.ServerUpdate"
& $dn $td "$g\Sons.dll"         -il "Robby.UpdateAnimationVars"
```

Record the verified signatures and `[CallerCount]` values in `NOTES.md`. Pay special attention to whether `TickActorMovementServer` handles gravity/grounding or Bolt transform sync — if it does, skip prefixing `TickActorMovementServer` and prefix `UpdatePathMove` + `UpdateAnimatorParamBlends` + `Robby.ServerUpdate` + `Robby.UpdateAnimationVars` instead while keeping `ClearPath()` + `HoldAtTarget()` active.

---

## 3. Exact File-by-File Code Changes

### 3.1 `CombatSquad\Patches\SquadPatches.cs`
Keep `PatchVailChooseNextAction` (L39–52), and add zero-allocation prefixes for the verified methods from Phase 0:

```csharp
[HarmonyPatch(typeof(VailActor), nameof(VailActor.UpdatePathMove))]
internal static class PatchVailUpdatePathMove
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null || __instance.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.UpdateAnimatorParamBlends))]
internal static class PatchVailUpdateAnimatorParamBlends
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null || __instance.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.ServerUpdate))]
internal static class PatchRobbyServerUpdate
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null || __instance._actor.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance._actor.Pointer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.UpdateAnimationVars))]
internal static class PatchRobbyUpdateAnimationVars
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null || __instance._actor.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance._actor.Pointer);
    }
}
```
*(Also add `VailActor.TickActorMovementServer` prefix **only if** Phase 0 `TypeDump` confirms it does not handle grounding/Bolt sync; do NOT prefix `VailActor.Tick`.)*

### 3.2 `CombatSquad\Data\SquadSaveData.cs`
Bump `Version = 3` (existing `Version = 2` saves load cleanly with default `StayInBase = true`):
```csharp
public bool StayInBase { get; set; } = true;
```

### 3.3 `CombatSquad\Config\SquadConfig.cs`
Add two live-tunable Animator speed entries so `PlayerRobby`'s walk vs. jog blend can be calibrated without recompiling:
- `WalkAnimSpeed` (`float`, default `0.18f`, range `0.08f–0.45f`)
- `JogAnimSpeed` (`float`, default `0.55f`, range `0.35f–1.00f`)

### 3.4 `CombatSquad\Core\CompanionMember.cs`
1. Add explicit locomotion state and cached post fields:
   ```csharp
   public enum SoldierLocomotionState
   {
       IdleAtPost,
       WalkingToGoal,
       JoggingToThreat,
       EngagingRanged,
       WorkingAtStation
   }

   public SoldierLocomotionState LocomotionState { get; set; } = SoldierLocomotionState.IdleAtPost;
   public float TargetAnimSpeed { get; set; }
   public float CurrentAnimSpeed { get; set; }
   public Quaternion DesiredRotation { get; set; } = Quaternion.identity;
   public bool HasDesiredRotation { get; set; }
   public bool HasCachedPost { get; set; }
   public Vector3 CachedPostAnchor { get; set; }
   public Vector3 CachedPostSpot { get; set; }
   public float IdleDwellUntil { get; set; }
   ```
2. Update `IsBaseAnchored` (L57–60):
   ```csharp
   public bool IsBaseAnchored =>
       Record.HasAnchor &&
       Record.StayInBase &&
       Record.Order != SquadOrder.Follow &&
       Record.Order != SquadOrder.Attack;
   ```
3. Update `SetAnchor(Vector3 pos)` (L84–90) to invalidate `HasCachedPost = false;` and `IsHoldingAtGoal = false;`.
4. Update `SetModControlled(bool active)` (L187–235):
   - When `active == true`, also call `LiveActor.ClearPath();` and `LiveActor.HoldAtTarget();` (wrapped safely if signature verified in Phase 0), and clear `PushDoor`, `Repair`, `BuildFire`, `ClearBrush`, `CatchFish`, `Emote`, `PointAtEnemies`, `Speed = 0f`.
   - Add `public void EnforceNativeSilence()` called in `AiDecisionTick`: if `LiveActor._hasPath || LiveActor._hasMoveToTarget`, call `LiveActor.ClearPath(); LiveActor.HoldAtTarget();`.

### 3.5 `CombatSquad\CombatSquadMod.cs` & `CombatSquad\Core\SquadManager.cs`
1. **Split Ticks (`CombatSquadMod.cs` L17, L87–115)**:
   - Call `SquadManager.LocomotionTick(Time.deltaTime)` **every frame** inside `OnTick()`.
   - Change `FastTickInterval` to `AiTickInterval = 0.20f` (5 Hz) calling `SquadManager.AiDecisionTick(dt)`.
   - Keep `SlowTick()` at `0.50f` (2 Hz).
2. **Fix Recruitment (`SquadManager.cs` L443–460)**:
   - Call `sim.RemoveActorFromFamily(spawnedWs);` right after `spawnedWs._alwaysRelevant = true;`.
   - Initialize `HasAnchor = true`, `AnchorX/Y/Z = origin`, and `StayInBase = IsBaseRole(initialRole)` (`Guard`, `Builder`, `Cook`, `Gatherer` = `true`; `Soldier`, `Hunter`, `Medic` = `false` or `true` per preference).
3. **Fix `SetMemberRole` (L515–546), `SetMemberOrder` (L548–575), and `ExecuteSquadOrder` (L594–628)**:
   - **Remove** `m.Record.HasAnchor = false;` from `SetMemberOrder` (L563–566) and `ExecuteSquadOrder` (L614–617)! `Follow` temporarily overrides movement while preserving the saved `BaseAnchor`.
   - **Remove** `m.SetModControlled(false);` from `SetMemberRole` (L537) and `SetMemberOrder` (L570) — recruited soldiers stay mod-controlled continuously.
   - Add `SetMemberBaseAnchor(int uniqueId, Vector3 pos, ulong requesterId)` and `SetMemberStayInBase(int uniqueId, bool stayInBase, ulong requesterId)` (plus squad-wide variants) that update `Record`, invalidate `HasCachedPost`, and broadcast sync.
4. **Add `[squad debug <callsign|all>]` (`CombatSquadMod.cs` L132–155)**:
   - Logs a 1-second snapshot for 10 seconds to `_Redloader\Latest.log` printing: `LocomotionState`, `IsModControlled`, `IsBaseAnchored`, `StayInBase`, `HasAnchor`, `Order`, `CurrentAnimSpeed`, `TargetAnimSpeed`, `anim.GetFloat("Speed")`, `actor._hasPath`, `actor._hasMoveToTarget`, `DistGoal`, `DistAnchor`, and `CombatTarget != null`.

### 3.6 `CombatSquad\Core\NavigationModule.cs`
1. **Separate Decision vs. Frame Locomotion**:
   - `NavigateToward(...)` (called from 5 Hz `AiDecisionTick`) updates `member.LocomotionState`, `member.TargetAnimSpeed` (`0f`, `WalkAnimSpeed`, or `JogAnimSpeed`), `member.DesiredRotation`, and `ABPath` waypoints — it does **not** directly spam raw `anim.SetFloat("Speed", 0.30f)` at 20 Hz.
   - New `NavigationModule.TickFrameLocomotion(CompanionMember member, float dt)` (called every frame from `SquadManager.LocomotionTick(dt)`):
     - Smoothly damps `member.CurrentAnimSpeed = Mathf.MoveTowards(member.CurrentAnimSpeed, member.TargetAnimSpeed, dt * 3.5f);`
     - Snaps `if (member.TargetAnimSpeed == 0f && member.CurrentAnimSpeed < 0.02f) member.CurrentAnimSpeed = 0f;`
     - Writes `anim.SetFloat("Speed", member.CurrentAnimSpeed);` and applies `actor._goalRotation = member.DesiredRotation;` (when `HasDesiredRotation`).
2. **Hysteresis & Leash Enforcement**:
   - `ArriveRadius = 1.6f`, `ResumeRadiusFollow = 5.0f`, `ResumeRadiusAnchor = 3.5f`.
   - When `member.IsBaseAnchored`, clamp `destination` to within `16.0f` of `AnchorOrCurrentPos` before requesting `ABPath`.
3. **Fix False Obstacles & Random Jumping**:
   - In `HandleStuckRecovery` (L302–352): raise `StuckCheckInterval` to `3.0f` (matching `Captives`), only check stuck when `member.CurrentAnimSpeed > 0.10f`, and **only call `actor.CheckAutoJump()` when `run == true`**.
   - In `HasObstacleRay` (L258–276): skip triggers, `VailActor` colliders, and foliage/terrain-detail layers (exclude `LayerMask.NameToLayer("Foliage")`, `"Bush"`, `"Grass"`, `"Water"`, `"Ignore Raycast"` if valid >= 0).

### 3.7 `CombatSquad\Roles\RoleBehaviors.cs` & `CombatModule.cs`
1. **Cache Formation Spot (`RoleHelpers.GetCachedPostSpot`)**:
   - In `EscortOrHold` (L120–132) and `GuardHere` (L230), only recompute `GetFormationSpot` when `!member.HasCachedPost` or `(anchor - member.CachedPostAnchor).sqrMagnitude > 1.0f`.
   - For `Follow` (L134–145, L206–215), once `member.IsHoldingAtGoal` and `(pos - leaderPos).sqrMagnitude <= 5.0f * 5.0f`, stay in `IdleAtPost` without recomputing `GetFormationSpot`!
2. **Eliminate Gatherer/Builder Infinite Pacing**:
   - In `BuilderRoleBehavior` (L409, L434) and `GathererRoleBehavior` (L576): use `float scanRadius = member.IsBaseAnchored ? 15f : 24f;`.
   - In `GathererRoleBehavior` (L595–602): set `member.RoleCooldownUntil = Time.time + (deposited ? 22f : 35f);`. While `Time.time < member.RoleCooldownUntil`, if `member.IsBaseAnchored`, walk calmly to `CachedPostSpot` once and hold in `IdleAtPost` (do not flip `IsHoldingAtGoal = false` repeatedly).
3. **Combat Kiting Clamping**:
   - `CombatModule.cs` L133–162 already clamps `approachGoal` and `kiteSpot` to `AnchoredBaseLeashRadius` when `member.IsBaseAnchored` — once Bug #3 is fixed, this clamp will actually stay active after `Follow -> Auto`! Also set `member.LocomotionState = SoldierLocomotionState.EngagingRanged` and `member.TargetAnimSpeed = 0f` at L178–183 so the frame-rate damper holds firing stance cleanly.

### 3.8 `CombatSquad\UI\SquadCommandUi.cs` & `CombatSquad\Network\SquadNet.cs`
- Add **"Set Base Here"** (sets `BaseAnchor` at player position without changing role) and **"Base Mode: ON / OFF"** (`StayInBase` toggle) buttons to the Command Panel (following the existing `.PHeight()` / `"EE"` row layout in `SquadCommandUi.cs`).
- Add matching packet kinds in `SquadNet.cs` and include `StayInBase` in `SquadSync` serialization.

---

## 4. Build & In-Game Acceptance Tests

1. Build cleanly with zero errors:
   ```powershell
   & "$env:USERPROFILE\.dotnet\dotnet.exe" build "c:\Users\nurha\coding\SOTF\CombatSquad\CombatSquad.csproj" -c Debug
   ```
2. Launch on a dedicated test save (`--savegame <slot>`) and run `[squad debug Alpha]`:
   - **Calm Idle Test**: Assign `Builder` or `Guard` with no enemies/blueprints -> `Loc=IdleAtPost`, `AnimSpeed=0.00`, `hasPath=False`, `hasMoveTo=False` for 60+ seconds with zero fidgeting or jumping.
   - **Follow -> Auto Anchor Test**: Click `Follow Me`, walk 25m away, click `Role Auto` -> `HasAnchor` remains `True`, `IsBaseAnchored` returns to `True`, and the soldier walks calmly back to base.
   - **Outer Gate Lock Test**: With `Base Mode: ON`, walk outside your palisade wall -> soldier stays within 16m of `BaseAnchor` and does **not** open `DefensiveWallGateControl`.
   - **Combat & Return Test**: Lure an enemy within LOS -> soldier engages at range without backpedaling past 16m, then settles smoothly back into `IdleAtPost`.
   - **Save/Reload Test**: Save, quit to desktop, reload -> `StayInBase`, `BaseAnchor`, and calm idle persist with zero exceptions in `_Redloader\Latest.log`.