# CombatSquad — Verified Game API Notes

All types and members below were verified against the generated IL2CPP interop assemblies in `<GameDir>\_Redloader\Game\` and `<GameDir>\_Redloader\net6\` using `TypeDump` (RedLoader 0.8.6) and live `squad inspect` logs.

## Assemblies & Types
- **VailWorldSimulation** (`Sons.Ai.Vail.dll`, `Sons.Ai.Vail`):
  - `VailWorldSimulation.Instance()`, `TryGetInstance(out VailWorldSimulation)`
  - `InstantSpawnActor(VailActorTypeId typeId, Vector3 position, Quaternion rotation, State state, AreaMask areaMask, int variationId)`
  - `VailActorTypeId.Robby = 9`, `VailActorTypeId.PlayerRobby = 100`
  - `VailActorClassId.Cannibal = 1`, `Creepy = 2`, `Animal = 3`, `Other = 4`
  - `FindWorldActor(int uniqueId)`, `FindRobbyActor()`, `GetAllActors()`, `RemoveActor(WorldSimActor)`
  - `SetActorGpsLocator(WorldSimActor actor, bool active, int iconId)`
  - `TryDropItem(VailActor actor, int itemId, Vector3 position, Quaternion rotation)`
  - `GetPrefabForActorType(VailActorTypeId)`, `_robbyActors`, `_actorPools`
- **WorldSimActor** (`Sons.Ai.Vail.dll`, `Sons.Ai.Vail`):
  - `UniqueId`, `TypeId`, `ClassId`, `AlwaysRelevant` / `_alwaysRelevant`, `_outfitId`, `_position`, `_rotation`
- **VailActorPools** (`Sons.Ai.Vail.dll`, `Sons.Ai.Vail`):
  - `_poolsByType` (`List<PoolTypeList>`), `GetMaxActive(VailActorTypeId)`, `CreateActorPools()`
  - `PoolTypeList`: `id` (`VailActorTypeId`), `maxActive` (`int`), `_actors` (`List<VailActor>`)
- **VailActorManager** (`Sons.Ai.Vail.dll`, `Sons.Ai.Vail`):
  - `GetActiveActors()`, `FindActiveActor(WorldSimActor)`, `RemoveActor(VailActor)`
- **VailActor** (`Sons.Ai.Vail.dll`, `Sons.Ai.Vail`):
  - `TypeId`, `ClassId`, `UniqueId`, `GetWorldSimActor()`, `Position()`, `Rotation()`
  - `GetHealth()`, `GetMaxHealth()`, `IsDead()`, `IsDying()`, `DamageActor(float damage, bool preventDeath)`, `ForceDeath()`
  - `SetCurrentState(State newState, bool initialState)`, `InterruptCurrentAction(InterruptReason)`, `ClearActiveAction()`
  - `ChooseNextAction(Priority interruptPriority)` (returns `bool`), `IsValidStimuli(IStimuli)` (returns `bool`)
  - `SetOutfitIndex(int)`, `GetOutfitIndex()`, `_actorVariations` (`VailActorVariations`)
  - `_animator`, `_goalRotation`, `_meleeWeapons` (`List<MeleeWeapon>`), `SetPositionAndRotation(Vector3, Quaternion, bool)`
- **VailActorVariations** (`Sons.Ai.Vail.dll`, `Sons.Ai.Vail`):
  - `_outfits` (`List<Variation>`), `SetIndex(int)` — Verified on `Robby`: 11 outfits (`0=tactical(495)`, `1=tuxedo(492)`, `2=pyjamas(487)`, `3=leather jacket(493)`, `4=hoodie(490)`, `5=t-shirt(488)`, `6=suit(491)`, `7=leather jacket black(0)`, `8=spacesuit(639)`, `9=priest outfit(703)`, `10=flight attendant uniform(749)`).
- **Robby** (`Sons.dll`, `Sons.Gameplay`):
  - `_actor`, `_robbyRightHand`, `_axeHeld`, `_repairToolHeld`, `_injuredState` (`None=0, Injured=1, GettingUp=2`)
  - `SetInjuredState(InjuredState)`, `SetRightHandHeld(RightHand)`, `ServerHelpUp(Transform)`
  - `SetPlayerRaceClothingAndArmour(int race, List<int> clothingIds, int[] armourIds)`
- **Wearable / Soldier Systems** (`Sons.dll`):
  - `PlayerRaceSystem`: `ApplyRace(PlayerRace.Race)` (`White=0..LatinA=7`)
  - `PlayerClothingSystem`: `WearClothingList(IEnumerable<int>)`
  - `PlayerArmourSystem`: `WearArmourList(int[])`
- **Verified Animator Params on Robby** (live `squad inspect`):
  - Layers: `Base Layer(0)`, `UpperBody(1)`, `FullBody(2)`, `Additive(3)`
  - Key params: `Speed(Float)`, `Attack(Bool)`, `Repair(Bool)`, `BuildFire(Bool)`, `ClearBrush(Bool)`, `CatchFish(Bool)`, `Emote(Bool)`, `EmoteType(Int)`, `Dying(Bool)`, `injured(Bool)`, `Hide(Bool)`, `Cower(Bool)`, `BackAway(Bool)`
- **Structures & World Systems** (`Sons.dll`, `Sons.Item.dll`):
  - `StructureCraftingNode`: `Start()`, `StructureCraftingSystem` (read before adding), `GetNextRequiredIngredientId()`, `TryAddIngredient(int, int, bool)`, `IsStructureComplete()`
  - `StructureStorage`: `Awake()`, `_itemInstanceManager` (`ItemInstanceManager.TryAddItems(int, int, bool)`)
  - `DryingRackScrewStructure`: `Awake()`, `_hookPoints`, `HasAvailableHooks()`, `Sons_Ai_Vail_Inventory_IVailDropTarget_TryAddItem(int, int)`
  - `DryingRackHookPoint`: `_remainingCureTimeSeconds`
  - `CookingSurface`: `Awake()`
  - `ScrewStructureDestruction`: `Awake()`, `_structureHp`, `_currentHp`
- **UI & Tactipad** (`Sons.dll`, `Sons.Gui.dll`, `SonsSdk.dll`):
  - `LocalPlayer.RobbyInteraction.CreatePadAndPenIfNeeded()`, `ShowPadAndPen(bool)`
  - `RobbyWorldUi`: `ClearMenu()`, `AddCarouselMenu(int)`, `AddMenuItem(int, int, string, int)`, `GetSelection(int)`, `SetOrderFinishedAction(Action)`, `SetOrderCanceledAction(Action)`, `Show(bool)`
  - `SonsUiTools.CreateLinkUi(Transform, string, float, bool)`, `LinkUiElement.SetText(string)`
  - `AnimationHashes`: `RobbyPadRaiseHash`, `RobbyPadLowerHash`
- **Player & Vitals** (`Sons.dll`):
  - `LocalPlayer.Vitals`: `GainNutrients(float, bool)`, `Hydrate(float, bool)`, `ApplyHealing(float)`
  - `LocalPlayer.Inventory`: `StashRightHandItem(bool, bool, bool)`, `TryEquip(int, bool, bool, bool)`, `RightHandItem`
- **FMOD & Impacts** (`FMOD.Unity.dll`, `Sons.Weapon.dll`):
  - `FMOD_StudioSystem.TryGetInstance(out fmod, false)` -> `fmod.PlayOneShot(path, pos, null)`
  - `ImpactEffectManager.SpawnBlood(pos, rot, vel, networkRep)`
- **Doors, Gates & Hinges** (`Sons.Construction.dll`, `Sons.dll`):
  - `Construction.DefensiveWallGateControl`: `IsOpen`, `State` (`Idle=0, IsOpening=1, IsClosing=2`), `OpenGate()`, `CloseGate()`
  - `Construction.DefensiveWallGateInteraction`: `MpSync(DefensiveWallGateControl)`
  - `Construction.DefensiveWallGateStructure`: `Awake()`, `OnPostLoad()`, `GateToggled(bool)`
  - `Construction.DoorStructure`: `OnPostLoad()`, `OnElementsChanged()`, `IsLocked()`, `_isLocked`, `_cutEnabled`, `LockedDoorNavMeshCut(bool)`
  - `Construction.ShutterControl`: `IsOpen`, `State`, `ToggleShutter()`
  - `TheForest.World.AutomatedDoorSystem`: `Awake()`, `_locked`, `_state` (`Closed=0, Closing=1, Opened=2, Opening=3`), `StartOpening()`, `StartClosing()`
  - `DoorGeneric`: `OpenDoor()`, `ShouldOpen`
- **A* Pathfinding & Ranged Weapon Prefabs** (`AstarPathfindingProject.dll`, `Sons.Weapon.dll`, `Sons.Ai.Vail.dll`):
  - `AstarPath.active`, `AstarPath.StartPath(Path, bool, bool)`, `AstarPath.GetNearest(Vector3, NNConstraint)`
  - `ABPath.Construct(Vector3, Vector3, OnPathDelegate)`, `Path.IsDone()`, `Path.CompleteState` (`Complete=2, Partial=3`), `Path.vectorPath`
  - `NNConstraint.Walkable`, `GraphMask.everything`, `VailActor.GetNavGraphMask()`, `VailActor.CheckAutoJump()`, `VailActor._animator` (`PointAtEnemies(Bool)`, `PushDoor(Bool)`)
  - `Sons.Weapon.RangedWeapon._trajectoryPathPrefab`, `RangedWeaponController._gunShotAudioEvent`, `RangedWeaponController._muzzleFlashPrefab`, `MuzzleFlash.Fire()`

## Phase 0 Verified Locomotion & Action Signatures (v0.3.2)
Verified via `TypeDump` + `dnlib` `CallerCountAttribute` inspection against `<GameDir>\_Redloader\Game\Sons.Ai.Vail.dll` and `Sons.dll`:
- `Sons.Ai.Vail.VailActor.ChooseNextAction(Priority)` -> `Boolean`, `CallerCount(0)` (inlined by IL2CPP; keep existing patch + patch `PerformAction`/`UpdateActiveAction`)
- `Sons.Ai.Vail.VailActor.PerformAction(Group, IStimuli, Thought, Boolean)` -> `Void`, `CallerCount(2)` — **Patch Prefix**
- `Sons.Ai.Vail.VailActor.UpdateActiveAction()` -> `Boolean`, `CallerCount(1)` — **Patch Prefix**
- `Sons.Ai.Vail.VailActor.UpdatePathMove()` -> `Void`, `CallerCount(3)` — **Patch Prefix**
- `Sons.Ai.Vail.VailActor.SetPathGoalRotation()` -> `Void`, `CallerCount(5)` — **Patch Prefix**
- `Sons.Ai.Vail.VailActor.UpdateAnimatorParamBlends(Single deltaTime)` -> `Void`, `CallerCount(2)` — **Patch Prefix**
- `Sons.Ai.Vail.VailActor.TickActorMovementServer(Single deltaTime)` -> `Void`, `CallerCount(1)` (158 xrefs; handles grounding & Bolt sync — **DO NOT patch**)
- `Sons.Ai.Vail.VailActor.ClearPath()` -> `Void`, `CallerCount(6)` — **Call on takeover & in `EnforceNativeSilence`**
- `Sons.Ai.Vail.VailActor.HoldAtTarget()` -> `Void`, `CallerCount(0)` — **Call on takeover & in `EnforceNativeSilence`**
- `Sons.Gameplay.Robby.ServerUpdate()` -> `Void`, `CallerCount(0)` (inlined into `Robby.Update()` — **DO NOT patch**; patch callees below)
- `Sons.Gameplay.Robby.UpdateAnimationVars()` -> `Void`, `CallerCount(1)` — **Patch Prefix**
- `Sons.Gameplay.Robby.ServerUpdateOrders()` -> `Void`, `CallerCount(2)` — **Patch Prefix**
- `Sons.Gameplay.Robby.ServerUpdateWaitingForOrders()` -> `Void`, `CallerCount(2)` — **Patch Prefix**
- `Sons.Ai.Vail.VailWorldSimulation.RemoveActorFromFamily(WorldSimActor actor)` -> `Void` — **Call on spawn**

## Verified v0.4.0 APIs (Invincibility, Sleeping Base, Camps, Blueprints)
- **Builder Invincibility (`VailActor` / `Robby`)**:
  - `VailActor.DamageActor(Single, Boolean)` -> `Boolean`, `CallerCount(2)` — **Patch Prefix**
  - `VailActor.ReceivedDamage(...)` -> `Void`, `CallerCount(1)` — **Patch Prefix**
  - `VailActor.HandleKnockBack(...)` -> `Void`, `CallerCount(1)` — **Patch Prefix**
  - `VailActor.OnEnterDying()` -> `Void`, `CallerCount(2)` — **Patch Prefix**
  - `VailActor.ForceDeath()` -> `Void`, `CallerCount(2)` — **Patch Prefix**
  - `Robby.SetInjuredState(InjuredState)` -> `Void`, `CallerCount(5)` — **Patch Prefix**
- **Sleeping / Last Base**:
  - `Sons.Gameplay.SleepingManager.DoSleep()` (`CallerCount(3)`), `OnWakeUp()` (`CallerCount(1)`)
- **World Camps / Zones**:
  - `Sons.Ai.Vail.StimuliTypes.CampSiteStimuli`
  - `VailWorldSimulation.GetVailZones()` -> `List<VailZoneBase>`, `ZoneType()` (`CannibalVillage=0, CreepyCave=1, Bunker=2`), `GetCenterPosition()`
- **Blueprints**:
  - `Sons.Crafting.Structures.StructureCraftingNode.StructureNodes` (static `List<StructureCraftingNode>`), `GetMaxDiameter()`, `GetNextRequiredIngredientId()`, `TryAddIngredient(int, int, bool)`, `IsStructureComplete()`
  - **v0.4.2 Builder Traps Verified**:
    1. `DontDestroyOnLoad` + `BoltEntity.isAttached`: In singleplayer, live placed objects can sit in `DontDestroyOnLoad` with `BoltEntity.isAttached == false` (returns `true` only when Bolt multiplayer is active). `IsTemplatePrefab` must only require `BoltEntity.isAttached` when `BoltNetwork.isServer || BoltNetwork.isClient`, and live `StructureCraftingNode.StructureNodes` / `StructureCraftingSystem._activeStructureNodes` entries should be trusted directly.
    2. `StructureCraftingNode` multi-ingredient resolution: `TryGetNextBlueprintIngredient` should query `GetNextRequiredIngredientId()` first (respecting `_requiresAllPreviousIngredients`), then `Sons_Ai_Vail_IVailCraftingNode_GetNextItem`, then iterate `_craftingIngredientLinks` with per-link isolated `try/catch` and validate `NextAddTransform()` is within 15m of `node.transform.position` before using its position; base radius filtering must always include `node.transform.position`.
    3. `TryAddIngredient` / fallback: If `TryAddIngredient(id, 1, false)` returns `false`, `TryContributeToBlueprint` falls through `Sons_Ai_Vail_IVailCraftingNode_TryAddItem(id, 1)` and per-link `CraftingIngredientLink.TryAddIngredient(linkId)` + `RefreshIngredientUI()` before temporarily skipping unbuildable nodes.
  - **v0.4.3 Persistence & Spawn Raycast Traps Verified**:
    1. `VailWorldSimulation` does not serialize `PlayerRobby` or `RemoveActorFromFamily` custom actors across save/reload (`sim.FindWorldActor(rec.UniqueId)` returns `null`). `RestorePendingMembers` must wait until `LocalPlayer.IsInWorld`, give vanilla `3s` to reattach, and then call `RespawnSavedMember` (updating `rec.UniqueId` to the new actor ID).
    2. Spawn ground raycasts must start at `refY + 1.15f`, reject hits above `refY + 0.65f` (`normal.y < 0.72f`, `SolarPanelStructure`, `ElectricDeviceStructure`, `FenceStructure`, `DeckRailStructure`), and verify `1.8m` upward headroom so actors never spawn on rooftops or solar panels.
  - **v0.4.4–v0.4.5 Unplaced Preview Blueprint Exclusion Verified**:
    - Holding a placement ghost in `PlayerStructurePlaceAction` (`LocalPlayer.Inventory._playerStructurePlaceAction`) creates a `StructureCraftingNode` (`_defaultPlaceOperation.PreviewStructureNode`, `_treeStructurePlaceOperation.PreviewStructureNode`, or `_multiplePlaceOperation._nodesBetweenPoints`) that runs `Start()` and is found by `FindObjectsOfType<StructureCraftingNode>()`, and is NOT in `StructureCraftingSystem._activeStructureNodes`.
    - **Trap (`_isActive`)**: `StructureCraftingNode._isActive` is the player proximity/`[E]`-interact trigger flag (`GrabEnter`/`GrabExit`), NOT "placed vs preview" — requiring `_isActive == true` hides every placed blueprint whenever the player steps away! Filter ONLY by `!_pendingDestroy`, `!IsUnplacedPreviewBlueprint(node)`, and membership in `StructureCraftingSystem._activeStructureNodes`.
