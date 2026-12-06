# 04. Game API cookbook

Recipes verified in the running game (RedLoader 0.8.6) unless marked otherwise. Field names starting with `_` are private fields of game classes: the interop exposes them as public properties.

Contents: [Player](#player) · [Inventory](#inventory) · [Items](#items) · [Crafting](#crafting) · [Custom blueprint structures](#custom-blueprint-structures) · [Structures, damage and power](#structures-damage-and-power) · [Sound](#sound) · [Particles and impacts](#particles-and-impacts) · [Ballistic throws](#ballistic-throws) · [World queries](#world-queries) · [Input](#input) · [Native interaction icons (LinkUi)](#native-interaction-icons-linkui) · [UI](#ui) · [Rendering and materials](#rendering-and-materials) · [Localization](#localization) · [AI (Vail)](#ai-vail) · [Kelvin, Virginia, grab bags and the tactipad](#kelvin-virginia-grab-bags-and-the-tactipad) · [Gardening](#gardening) · [Cooking pot](#cooking-pot) · [Useful ids](#useful-ids)

## Player

`TheForest.Utils.LocalPlayer` (static, in `Sons.dll`; it is **not** in the `Sons` namespace):

| Member | Notes |
|---|---|
| `IsInWorld` | `CurrentView == World`. False in inventory, book, menus, cutscenes, death |
| `IsInInventory`, `IsInMidAction`, `CurrentView` | |
| `Transform`, `GameObject`, `MainCamTr`, `Animator` | |
| `Inventory` | `TheForest.Items.Inventory.PlayerInventory` |
| `Vitals` | `SetHealth(f)`, `SetStamina(f)`, `SetFullHealth()`, `SetFullness(...)`, `SetHydration(...)` |
| `FpCharacter` | `SetWalkSpeed(f)`, `SetRunSpeed(f)`, `SetSuperJump(f)`, `SetIsInMidAction(bool)` |
| `RobbyInteraction` | the player's tactipad (`PlayerRobbyInteraction`) |
| `Stats.IsRecoveringFromAction` | true for a moment on **every melee swing**, not only while getting up after a knockdown. Never read it alone as "the player is down"; count it only while the player was already down |
| static `TeleportTo(Vector3[, Quaternion])`, `SetLookRotation(...)`, `SetMenuLock(bool enable, bool pauseGame)` | signatures verified; behavior of `TeleportTo` not tested |

- Simple teleport: `LocalPlayer.Transform.position = pos`. Into caves/bunkers use `TheForest.DebugConsole.Instance._gotoCoords("x y z")`: it loads the interior; a direct position change leaves you outside the cave streaming.
- The camera is driven by `SimpleMouseRotator` components on the body (yaw) and camera (pitch). `MainCamTr.LookAt` gets overwritten. See [09-testing](09-testing.md#aiming-the-camera).
- Console helpers from code: `DebugConsole.Instance._godmode("on")`, `._setTimeOfDay("...")`, `._freecamera("on")`.
- Loading a save puts the player where the save was made.

## Inventory

`PlayerInventory` (verified signatures):

```csharp
Open(); Close(bool forceClose);
AddItem(int id, int count, bool preventAutoEquip, bool wasCrafted, ItemInstance instance);
RemoveItem(int id, int count, bool allowOverflow, bool equipPrevious, bool removeFromQuickSelect, ItemInstance instance, bool instantDestroy);
Owns(int id, ...); AmountOf(int id, bool includeEquipped, bool checkNextSlot); HasRoomFor(int id, int count); GetMaxAmountOf(int id);
DropFakeItem(int id, int count); DropItemFromInventory(int id, out GameObject pickup);
TryEquip(int id, bool pickedUp, bool memorize, bool forceFirstLook); StashRightHandItem(bool, bool, bool); IsRightHandHolding(int id);
```

Common calls: `AddItem(id, n, true, false, null)`, `RemoveItem(id, n, false, false, false, null, false)`, `AmountOf(id, false, false)`.

- Owned items: `Inventory._itemInstanceManager._itemsMap` (keys = item ids). Items from other mods show up too.
- `AmountOf(id, includeEquipped: false, ...)` counts only what is not in your hands. Stones carried in the arms (640) count in `AmountOf` but are not in `_itemInstanceManager`.
- Inventory full: `DropFakeItem(id, n)` drops the overflow as a pickup.
- `DropItemFromInventory(id, out go)` **only spawns the pickup and never removes the item**. In single player / host, `go` is the new pickup; on a client it asks the host and returns `go = null`. Remove the item yourself (`_itemInstanceManager.RemoveItems(id, 1, false)`) when `go != null` or `BoltNetwork.isClient`, and only if the count did not change.
- `TryEquip` can return `false` and still equip, or fail right after other scripted equips: check `RightHandItem` instead of the return value.
- Put the held item away and back: `StashRightHandItem(false, false, true)`, remember `RightHandItem._itemID`, later `TryEquip(id, false, false, false)`.
- Eat or drink by id: `ItemHotkeyController._instance.DoConsumedItemHotkey(-1, id)`. Wear: `TriggerItemHotkeyFromInventory(-1, id)`.
- `_equipmentSlotsIds` is null during `OnGameStart`: guard before iterating.
- `InventoryLayoutItemGroup.OnInteractWithItem` throws unless the 3D mat is open.

Item data (`Sons.Items.Core.ItemDatabaseManager.ItemById(id)` → `ItemData`): `_id`, `_name` (internal, English), `_uiData` (`_title`, `_titlePlural`, `_description`, `_icon`, `_outlineIcon`, `_rightClick`), `_type` flags (`Sons.Items.Core.Types`: `Equippable`, `Droppable`, `CraftingMaterial`, `Craftable`...; write it fully qualified, `Types` is ambiguous), `_guiType`, `_equipmentSlot`, `_weaponType`, `_compatibleAmmo`, `_isVolumeContainer`, `_heldPrefab`, `_pickupPrefab`, `_propPrefab`.

## Items

### Register a new item

- Quick: `ItemTools.CreateAndRegisterItem(id, name, maxAmount, icon, description)` (clones Feather).
- Better: clone a similar item and change it:

```csharp
var item = Object.Instantiate(ItemDatabaseManager.ItemById(477));
item._id = MyId; item._name = "MyClub";
item._uiData._itemId = MyId; item._uiData._title = "My club"; item._uiData._translationKey = null; item._uiData._description = "...";
ItemTools.RegisterItem(item);
```

- **Register in `OnSdkInitialized` and again in `BeforeLoadSave`** (`IOnBeforeLoadSaveReceiver`). Registered only in `OnGameStart`/`OnGameActivated`, the item is dropped from the inventory on a cold start (it works after returning to the menu, which hides the bug).
- Pick an id range far from vanilla ids (vanilla is < 1000) and from other mods.

### Inventory model (the 3D mat)

- `new ItemTools.ItemBuilder(prefab, item).AddInventoryItem(localPos)` in `OnGameStart` (needs `LocalPlayer.Inventory`). It instantiates the prefab, so you can destroy yours afterwards. (Mind the GC bug in [03](03-sdk-api.md#itemtools-sonssdkitemtools).)
- Meshes must be on layer `LayerMask.NameToLayer("Inventory")` (23) or the `InventoryCamera` doesn't draw them. Each mesh needs a `BoxCollider` for hover.
- Positions are local to `InventoryLayoutGroups`. Free, visible spot: left of the guitar, `x ≈ -2.45`, `z` 1.75 or 2.6. Gun cases open upwards and cover `z > 2.4` for `x` between -1 and 0.6.
- Cloning a vanilla group (`ItemTools.GetInventoryLayoutItemGroup(id)`): vanilla groups have `_startDisabled = true`. On the clone set `_itemId`, `_itemData`, `_startDisabled = false`, `SetActive(true)`, or it never appears. Instantiate while the source is inactive.
- The game toggles the group's `ItemRenderable` **child**, not the group root. Put your model under that child.
- In InWorld/Inventory groups the loaded model is a **sibling** of the `ItemRenderable`, not a child: scaling the renderable does nothing. Postfix `Endnight.Rendering.AssetReferenceRenderable.OnLoadDone`, `TryCast<ItemRenderable>()`, and edit the children of `transform.parent`. In held prefabs the model is a child.
- Renderables load asynchronously (Addressables): the mesh and colliders arrive frames later. Wait until a `Renderer` exists.

### Held item

- Clone `_heldPrefab` under an inactive `DontDestroyOnLoad` parent, set `HeldItemIdentifier._itemId` and every `ItemRenderable._itemId`.
- Add `new InventoryProps.PropDefinition { _heldLocator = <the base item's>, _itemId = MyId }` to `LocalPlayer.Inventory.InventoryProps._propDefinitions`, or equipping throws in `GetPropDefinitionForItem`.
- **Remote players** use their own `InventoryProps`: do the same in a prefix on `CoopPlayerRemoteSetup.AddHeldItem`, or other players see nothing in your hands.
- Composed models (several vanilla parts): instantiate the parts' `ItemRenderable` **under an inactive parent**, set `_itemId`, `_createRenderableAsChild = true`, `_applyLayerToRoot/_applyLayerToChildren`, `_useSheenMaterial`, then `SetParent(model, false)`. Instantiated active, the part loads with prefab values at its native pose.
- Club held prefab layout: root `HeldItemIdentifier` + `ClubWeaponController`; `collide` (`weaponInfo`, Rigidbody, colliders), `LowerColliders`, `ImpactPoint` (move it to your tip), `Renderable`.
- Block the melee swing for your held item: prefix `GenericMeleeWeaponController.AttackButtonDown/AttackHeld/CanStartAttack` and compare `HeldItemIdentifier._itemId`.
- Ground "smash": `ShouldGroundAttack()` runs on click and **every frame during a held swing** (cache in a postfix). If it stays true the combo repeats 4 times from one click: gate with `DoingGroundAttack() && !IsAttackHeld()`. The hit lands ~0.55–0.6 s after `DoGroundAttack()`.
- Mesh sizes (local X×Y×Z m): Rock 393 0.22×0.11×0.23, Stone 640 0.63×0.29×0.44, Rope 403 0.63×0.07×0.13, Stick 392 0.05×0.06×0.71 (along Z), Bone 405 0.11×0.08×0.59. Held frame: +Y up the handle, +Z the striking face.

### Pickup

- `new ItemTools.ItemBuilder(model, item).SetupPickup(model)` clones the DeerHide pickup. The clone stays active in the scene: deactivate it and `DontDestroyOnLoad` it.
- The pickup prefab has a `BoltEntity` (`CoopDynamicPickUp`): in multiplayer a cloned pickup needs its own registered prefab id ([07](07-multiplayer.md#custom-bolt-prefabs)).
- Plural in the HUD: `item._uiData._titlePlural` + `LocalizationTools.ItemsTable.AddEntry($"I_{id}_PLURAL", text)`; without an entry the game appends "s". The published mods also set `I_{id}` (title) and `I_{id}_DESC` (description) in the same table for translated names.
- Collect from code: `PickUp.Collect()` (runs on the player who picks up). Pickup sound: `GetPickupPrefab(id).GetComponent<PickUp>()._onPickupAudioEvent`.
- Show a vanilla model without a new item: `ItemTools.GetPickupPrefab(id).GetComponent<PickUp>()._itemRenderable`, instantiate under your root, remove its colliders.

## Crafting

- Recipe: `new ItemTools.RecipeBuilder().AddIngredient(id, n).AddResult(id).Animation(ItemTools.CraftAnimations.CraftedClub).BuildAndAdd()` at startup. **Never build recipes or patch `LayoutItem`/`AssetReferenceRenderable` from a live-loaded script**: it crashes.
- Result model on the mat: clone `ItemTools.GetCraftingResultLayoutItemGroup(otherId)` (it searches the children of `CraftingSystem._craftingResultLayoutGroups`).
- Recipe data: `CraftingSystem._recipeDatabase._recipes`, `r._ingredients[i].ItemId/.Count/.IsReusable`, `r._resultingItems[i].Id`, `r._recipeType`.
- An item that should go on the mat needs `CraftingMaterial|Craftable` flags **and** an `IngredientLayoutItemGroup` in `CraftingSystem._ingredientLayoutItemGroups`. Items without a vanilla recipe (golf ball 524) have an inactive group in `CraftingSystem/UnusedIngredientLayoutGroups/<Name>IngredientLayoutGroup`: in `OnGameStart` `SetParent(_ingredientLayoutGroups, false)` + `SetActive(true)`; if `_isInitialized`, also `_ingredientLayoutItemGroups.Add(group)`. That model has no collider or `MouseEventsProxy`: add a `SphereCollider` and a `Endnight.Utilities.MouseEventsProxy` whose `_mouseEnter/Exit/OverEvent` call the layout item's `OnMouseEnter/Exit/Over` once the `MeshRenderer` appears.
- The COMBINE button comes from `ItemData._uiData._rightClick` (`ItemUiData.RightClickCommands.Combine`).
- The gear on the mat (`HudGui.ShowValidCraftingRecipes`) hides recipes whose result is at max (vanilla behavior).
- **Crafting without the mat**: `CraftingSystem` (`LocalPlayer/InventorySystem/CraftingSystem`) is inactive while the mat is closed and its methods throw. Craft by hand: check `AmountOf`, `HasRoomFor(result, n)`, `RemoveItem` the non-reusable ingredients, `AddItem(result, n, true, true, null)`. Use recipes with `_recipeType == CraftNewItem` and `!_useContainerDataForResultingItems`.
- Probe helpers: `CraftingSystem.AddIngredient(inventory.GetItemInstanceOfType(id))`, `TryCombineIngredients()`, `StashAllIngredients()`.

## Custom blueprint structures

`SonsSdk.Building.CustomBlueprintManager`:

```csharp
var reg = new ScrewStructureRegistration(prefab, recipeId, "Name");
CustomBlueprintManager.SetupObjectAsCraftingNode(reg);
CustomBlueprintManager.CreateBookPage(recipe, null, pageTexture);
CustomBlueprintManager.OnCraftingNodeCreated.Subscribe(node => ...);
```

- The SDK builds the crafting node from `prefab` (Bolt prefab id = `recipeId - 1`) and a second copy as the built prefab (id = `recipeId`). Don't reuse those two ids.
- **Native crash fix (required):** the SDK adds the injected `PrefabComponentEnabler`, whose `ComponentsToEnable` list is invisible to the IL2CPP GC. After a few GCs the list is freed and the next placement asks Unity for ~42 GB and dies. Pin it:

```csharp
static readonly List<object> Kept = new();
static void Pin(GameObject go)
{
    if (go.GetComponent<UnityUtils.PrefabComponentEnabler>() is { } e && e.ComponentsToEnable.Get() is { } list) Kept.Add(list);
}
```

  Call it for `recipe._builtPrefab` and for the node prefab. Every mod that uses `SetupObjectAsCraftingNode` without this has a latent crash.
- Each renderer with a `StructureCraftingNodeIngredient` is one unit of that item. `_requiresAllPreviousIngredients = true` gives a fixed order like vanilla.
- The SDK instantiates `prefab` at the origin. Don't offset the prefab (e.g. y −1000): the node inherits it.
- The recipe is cloned from Bone Chair (25). `_alignToSurface = true` makes the ghost red on any slope: set `recipe._alignToSurface = false` for upright objects.
- Ghost look: add `StructureGhostSwapper` to the node's renderers in `OnCraftingNodeCreated` and call `Enable(false)`. On the prefab it would leave the finished structure ghostly.
- Book page title: `_pageTitleLocalizationId` resolves in `LocalizationTools.ItemsTable` (not the BlueprintBook table). Add entries for it and for the recipe's `_localizationId`.
- Structure names on the page (the labels above each blueprint, `BlueprintBookController._topBlueprintName` / `_bottomBlueprintName`) come from `BlueprintBookController.GetTranslation(recipe._localizationId)`, which reads the **Items** table (vanilla `BLUEPRINT_LEG_LAMP` is only there). Without `LocalizationTools.ItemsTable.AddEntry(recipe._localizationId, name)` for every custom recipe, the book shows your blueprints without a name. Set the entries again when the language changes.
- Replace the finished structure: prefix `StructureCraftingNode.StructureCompleted`, filter `__instance._recipe._id`, spawn yours, `Destroy(__instance.gameObject)`, `return false`.
- **Half-built nodes of custom recipes are not restored** on load (the recipe doesn't exist at deserialize time). Save pose + `CountAddedIngredients()`, then on load `StructureCraftingSystem.PlaceStructureNode(recipe, pos, rot)` and one frame later `SetAddedIngredients(n, true)`.
- Built structures restore natively if your recipes are registered before deserialization: prefix the `ScrewStructureManager` `..._ScrewStructuresData__OnDeserialize` method and `PrefabDatabase.Find` ([07](07-multiplayer.md#custom-bolt-prefabs)). This keeps SaveId and wires.
- Complete a node from code: `node.TryAddIngredient(itemId, 1, true)` per ingredient. `SetAddedIngredients(n)` only moves visuals. On a freshly placed or restored node read `node.StructureCraftingSystem` first (the getter fills `_structureCraftingSystem`), or `TryAddIngredient` throws.
- `StructureCraftingSystem.PlaceStructureNode(recipe, pos, rot, true, default, true, false, null)` (host) places a node that replicates and saves like a player's. It turns on `InputState.StructureCrafting`: save `Sons.Input.InputSystem.GetState(InputState.StructureCrafting)` before and `SetState` it back after, or the player gets stuck without inventory or menus. In multiplayer the node appears a few frames later.
- `ScrewStructureDestruction.Awake` also runs on the node and on the SDK's built prefab (it is in the active scene for a moment): wait a frame, skip names containing `CraftingNode` and DDOL objects without an attached `BoltEntity`.
- In multiplayer, built structures and nodes live in `DontDestroyOnLoad` too. Find placed nodes with `Object.FindObjectsOfType<StructureCraftingNode>()` (active only) instead of filtering by scene, and do it once, not per tick ([08](08-performance.md)).
- Adjacent structures get parented by `ScrewStructureLinker.SetSupportingStructures` (every load); removing one takes the neighbours. A prefix that removes your own structures from `supportingStructure` prevents it.
- Test placement: `PlayerStructurePlaceAction` (`_defaultPlaceOperation.HasValidPlacementTarget`, `OnPlaceStructureNode()`); open a book page with `BlueprintBookController.OnInteractWithLayout(_blueprintBookLayoutItems[i])`, flip with `FlipPageForward(i)` (coroutine, retry until `_currentPageIndex == i`). With the book open `IsInWorld == false`.

## Structures, damage and power

- Breakable object: add `Sons.Weapon.DamageNode`, `_collider` = a non-trigger `BoxCollider`, `_autoFindCollider = false`, `SetUseBreak(true)`, `SetBreakAmount(n)`, `RepairBreak()`, `RegisterImpactCallback((Action<IImpactSender, IImpactData>)...)`, `RegisterBreakCallback((Action<IBreakSender, IImpactData>)...)` (interfaces without namespace, `Sons.Weapon.dll`). Player weapons hit layer `PickUp` (28); the tactical axe (379) does 12 damage.
- Melee hits on structures go through static `Construction.StructureDestructionManager.Damage(Structure, Transform attackSourceTr, IImpactData)`. A prefix returning false for your held item protects structures. `weaponInfo.CheckStructureImpact` is inlined: patching it does nothing.
- Structure HP: `ScrewStructureDestruction._structureHp/_currentHp`, `_impactMaterialType`, `_impactParticleType`. Destruction: prefix `ScrewStructureDestruction.DestroyStructure` (the `OnDestroyedStructure` event doesn't fire).
- Electric structure: clone LegLamp's `_builtPrefab` (recipe 85). The real wire connector is the child `WireHookPoint` (layer 21, `ScrewStructureWireConnector`): move it, don't create another. The device starts off: `structure._device.ToggleState(true)` so the grid counts its load. Powered = `PowerFlowIndicator._hasPower && !_isOverloaded`. Grid sound: `PowerGrid.StartPowerUpOrDownEvent(device)` (a prefix returning false silences one device).
- Clones of lights without rendering need `ElectricLight._materialPropertyBlock`.
- Native pole: `ElementProfile` 12 (`StandingStickProfile._prefab`). Logs on the ground: `StructureElement.ProfileID` 1, `transform.forward` = log axis.
- Storage: `StructureStorage.TryAddItems(id, n, false)`.
- Triggers: laptops/printers have trigger root colliders; raycast with `QueryTriggerInteraction.Collide`.
- `GrabEnter/GrabExit` arrive via `SendMessage` from the player's grabber. A structure collider around a device blocks them; call them yourself from your own raycast.

## Sound

The game uses FMOD Studio. `FMOD_StudioSystem` is in the **global namespace** (`FMOD.Unity.dll`).

```csharp
if (FMOD_StudioSystem.TryGetInstance(out var fmod, false))
    fmod.PlayOneShot("event:/physics/water/water_impact_small", pos, null);

var loop = fmod.GetEvent("event:/player/foley/climb/rope_slide");
loop.start(); loop.setPitch(1.2f); loop.set3DAttributes(FMODUnity.RuntimeUtils.To3DAttributes(pos));
loop.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT); loop.release();
```

- Overloads: `PlayOneShot(string, Vector3, ProcessEventInstanceDelegate)` and `PlayOneShot(string, Vector3, float volume, delegate)`. `ShouldBeCulled(path, pos)` explains silent one-shots far from the listener.
- List all events: `fmod.DumpAllEvents()`, or `fmod.System.getBankList` → `bank.getEventList` → `ev.getPath` (~85 banks, ~5700 events). Check `GetEventDescription(path, true).isOneshot` before `PlayOneShot`: loops must be stopped.
- Keep looping voice instances and `stop(ALLOWFADEOUT)` before starting another.
- Useful paths: `event:/SotF Events/player sounds/Impacts/Destroy_Plastic_Small`, `event:/physics/devices/break_laptop`, `event:/physics/water/water_impact_soft`, `event:/combat/weapons/stick/stick_dirt`, `event:/player/actions/casting_fishing_line`, `event:/player/foley/whoosh/stick_whoosh`, `event:/SotF Events/player sounds/Inv/Pickups/pickup_Fish`.
- `PlayOneShot` returns the `EventInstance`. Keep it and call `stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT)` to cut a long one-shot short (e.g. a pour sound when the pour ends).
- Sounds the game started itself (animation events, vanilla actions) can be found and stopped: `fmod.GetEventDescription(path, false)`, then `desc.getInstanceCount(out n)` / `desc.getInstanceList(out arr)`, and `stop` the instances.
- **Reusing a vanilla animation for another purpose** (an animator bool + `FpCharacter.SetIsInMidAction(true)`) usually also plays the vanilla action's sound events. To silence them, take the instance list of that event before triggering the animation, take it again right after, and stop only the new handles.
- Custom audio files: `SoundTools.RegisterSound` ([03](03-sdk-api.md#soundtools)).
- Engines: the golf cart's motor event is an electric hum with no rpm parameter (only `Motor_Load` and `GolfCart_Velocity` 0..1). For a combustion engine use the heavy cannibal's engine loop (`mutant_heavy_engine_idle_loop`, find its full path with `DumpAllEvents`); the outboard's own loop is `BoatEngine._idleEngineEvent`.
- **Check loudness without ears**: `instance.getChannelGroup(out var g)` then `g.getAudibility(out var a)` gives the final audibility after distance and mixing. Compare it with a vanilla loop at the same distance. For a real check, record the PC output (WASAPI loopback, e.g. Python `soundcard`) and A/B your sound on and off against the game's ambience. Master-bus metering from a mod returned nothing. Timbre still needs a human ear.

## Particles and impacts

- Vanilla impact effects: `Sons.Weapon.ImpactEffectManager.SpawnSurfaceImpactObject(ParticleType.Sparks | WaterImpact | Dirt, pos, rot, Vector3.zero, networkRep)` (also overloads with `SurfaceType`/`Transform`). `networkRep: true` replicates.
- Your own `ParticleSystem` needs the reference `UnityEngine.ParticleSystemModule` in the csproj.
- Parts of the `ParticleSystem` API are stripped. What works: configure the system once, then emit by hand with `ps.Emit(position, velocity, size, lifetime, Color32)` (the overload used in testing).
- Materials: reuse a game material instead of making one. Find it **once at setup** with `Resources.FindObjectsOfTypeAll<Material>()` by name (e.g. a water drip material) and keep it; with `ParticleSystemRenderer.renderMode = Stretch` it gives streaks like pouring water. Never search per frame or per emit (~145 ms, [08](08-performance.md)).
- Create the system lazily on first use and cache it (first creation ~15 ms).

## Ballistic throws

- Launch velocity for a target and an angle, analytically: with horizontal distance `d`, height difference `h`, angle `θ` and gravity `g = -Physics.gravity.y`, `v² = g·d² / (2·cos²θ·(d·tanθ - h))` (no solution when the denominator is ≤ 0: raise the angle or clamp the range).
- Landing point: step the arc in 0.1 s segments (`p(t) = p0 + v·t + ½·Physics.gravity·t²`) and `Physics.Raycast` each segment. Skip your own colliders (check the hit's root). Cheaper and deterministic compared with simulating rigidbodies.
- In multiplayer send the launch parameters, not the trajectory ([07](07-multiplayer.md#deterministic-visuals)).

## World queries

- Water: `Sons.Physics.WaterUtilities.WorldPositionDepthInWater(pos, ignoreOcean)` (0 on dry ground, ~2.1 at a lake bottom), `IsPointInWaterZone(pos, margin, ignoreOcean)`, `GetSeaLevel()` (14), `CastForWaterHeight`. Water is layer `Water`: `Physics.RaycastAll(..., QueryTriggerInteraction.Collide)`, keep hits on Water or non-triggers, sort by distance.
- Ground surface: `Sons.Gameplay.FootstepManager.Instance.GetUnderfootSurface(pos, false, 0)` (Grass, Dirt, Leaves, Mud...).
- Terrain height: `Terrain.activeTerrain.SampleHeight(p) + terrain.transform.position.y`.
- Raycasts: the first hit is often a `VailBushPusher` or an actor collider; iterate all hits.
- `Physics.SphereCastAll` is stripped: use `Physics.OverlapSphere` along the ray.
- Grass: **never call `AdvancedTerrainGrass.GrassManager.RemoveGrass`**, it edits the terrain detail data for good. The game hides grass by rendering `GrassProjectorRemoveGrass` meshes into an ortho texture around the camera. `EnvironmentCleanupManager.ClearGrass(tr, size)` is temporary (one frame, ~20 m range, one call per frame). Persistent: the planter prefab has a disabled `GrassRemover` MeshRenderer; enable a copy at ground height, scaled to your footprint.
- Distance activators (`Sons.Utils.DistanceActivationBase`) cache position in `OnEnable` (move objects while inactive); renderers turn on within `_activeRadius` (20 m) and off past `_radius` (50 m).
- Bunker interiors only render after entering through the door.
- **Waves**: the sea has real swell. `var h = new Crest.SampleHeightHelper(); h.Init(pos, minLength, false, null); h.Sample(out float height, out Vector3 normal)` gives the wave height and slope at a point (re-`Init` each time you sample a new point). A floating hull that uses the flat sea level (`WaterUtilities`) hovers above or sinks into the waves. Sample at the hull's centre and again ahead of the bow to lift the nose over a crest.
- Objects that are not active (props switched off by distance, unused prefabs in the scene) are missed by `FindObjectsOfType`. Use `Resources.FindObjectsOfTypeAll<Transform>()` **once**, filtered by `gameObject.scene` (assets have no valid scene) and name, then cache ([08](08-performance.md)).
- Time: `VailWorldSimulation.TimeInHours`. Seasons are 5 days; `SeasonsManager.LockSeason(s)`, restore with `LockSeason(prev); UnlockSeason()`.

## Input

- Game actions: `Sons.Input.InputSystem.InputMapping.@default.PrimaryAction` (left mouse), `.SecondaryAction` (right), `.Take` (press E), `.Open` (hold E), `.Reload`... Use `WasPerformedThisFrame()`, `IsPressed()`, `WasPressedThisFrame()`, `WasReleasedThisFrame()`, and check `LocalPlayer.IsInWorld`.
- Reading the game's own actions respects the player's rebinding. Prefer them over raw keys.
- Input states: `Sons.Input.InputSystem.GetState/SetState(InputState, bool)` (`Menu`, `Locked`, `StructureCrafting`, `Console`...).
- Callbacks that take `InputAction.CallbackContext`: pass `new InputAction.CallbackContext()`, never `default` (Il2Cpp struct, throws).
- Typed text: `Keyboard.current.add_onTextInput((Il2CppSystem.Action<char>)OnChar)`. Handle Backspace from the text event or `backspaceKey`, not both.

## Native interaction icons (LinkUi)

- `SonsUiTools.CreateLinkUi(parent, "screen.take", distance, refresh: true)` / `AddLinkUi(go, id, distance, true)` shows the game's own key icon on an object.
- Ids (from `UiManager._instance._elements`): `screen.take`, `screen.use`, `screen.open`, `screen.interact`, `screen.storageInteract`, `screen.takeAndUse`, `screen.iconOnly`, `screen.swapAmmo` (swap icon + R), `screen.shoulderTapOption`. There is no id for a plain R.
- E is two actions: `Take` (press) for `screen.take`, `Open` (hold) for `screen.open`. Read the one that matches the icon.
- Change the icon: `LinkUiElement.GetUiGameObject()` → child `RawImage`s (`Icon`, `IconOutlline`) `.texture`. The element comes from a pool shared with the game: restore the texture before hiding. `screen.interact` without a texture shows a rock; native textures include `PushHandIcon`, `GrabIcon`, `DropHandIcon`.
- The prompt shows only icon + key, no text. `HudGui._instance.DisplayGeneralMessage(text, s, ItemUiData)` shows text, but use it sparingly ([10](10-quality-and-design.md)).
- If prompts never show at all, the player may have turned the GUI off: `SonsGameSettings.cfg` `Gui.Gui` false → `UiManager.IsUiActive == false`.

## UI

- **SUI input-lock bug**: `RegisterNewPanel(id, true)` under an active parent (the default `SUI.SUIViewport`) runs `OnEnable` with the default state `Locked` and calls `InputSystem.SetState(Locked, true)`, which nothing clears: after the first close every key stays locked. Fix: register under an inactive holder, then `p.Root.SetActive(false)`, `p.Root.transform.SetParent(SUI.SUIViewport.transform, false)`, destroy the holder.
- Menu mode with a cursor: an empty `RegisterNewPanel(id, true)` shown with `TogglePanel`. `InputSystem.SetState(Menu)` alone leaves the cursor locked. `SonsTools.MenuMode(bool)` exists too.
- `EventTrigger` swallows scroll events even without a Scroll entry: add an `EventTriggerType.Scroll` entry that forwards to `scrollRect.OnScroll(e.Cast<PointerEventData>())`.
- `GameObject.Find` misses inactive objects: keep references.
- The UI renders in **linear color space**: alpha 0.97 lets bright content shine through. Use alpha 1 for opaque panels.
- Moving elements (tooltips, spinning icons) go on their own nested `Canvas` (+ `GraphicRaycaster` if clickable), so the window doesn't rebuild every frame.
- Runtime 9-sliced sprites: fill a `Texture2D` with `SetPixels32`, `Apply(false, true)`, `Sprite.Create(tex, rect, pivot, 100, 0, SpriteMeshType.FullRect, border)`, `Image.type = Sliced`.
- Embedded PNG atlas: `<EmbeddedResource Include="Assets\icons.png" />` (name `Namespace.Assets.icons.png`), `new Texture2D(2, 2, TextureFormat.RGBA32, true)` + `ImageConversion.LoadImage(tex, bytes, true)` (needs `UnityEngine.ImageConversionModule`). Show a cell with `RawImage.uvRect`; v starts at the bottom (`y = 1 - (row + 1) * size / height`). Bleed colors into transparent pixels or mipmaps get dark halos.
- Item icons: `ItemData._uiData._icon` is a non-readable `Texture`; `Graphics.Blit` into a RenderTexture + `ReadPixels` to copy it.
- Tactipad-style world UI and grab bags: see [below](#kelvin-virginia-grab-bags-and-the-tactipad).

## Rendering and materials

- `Application.onBeforeRender` is stripped. For objects that must follow the hand without jitter use `RenderPipelineManager.add_beginContextRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>>(OnRender))` in try/catch, keep the delegate in a static, run once per frame (`Time.frameCount`), with a `GlobalEvents.OnLateUpdate` fallback.
- Inventory/pickup item meshes use `Sons/Gui/SheenModel`: `_BaseColor` and `MaterialPropertyBlock` are ignored, only `_BaseColorMap` counts. Tint = `Graphics.Blit(src, rt, new Material(Shader.Find("UI/Default")) { color = c })` into an sRGB `RenderTexture`, then `SetTexture("_BaseColorMap", rt)`; cache per texture+color. `_albedoMultiplier` (default 0.01) is touchy: keep ≤ ×1.25.
- Kill the pickup glint on a visual copy: `m.SetFloat("_range", 0)` after the model loads.
- Other shaders take `material.SetColor("_BaseColor", c)`.
- Offscreen HDRP render (icons): instantiate the pickup prefab under an inactive holder, `ItemRenderable._useSheenMaterial = false`, reparent active, wait for a `Renderer`. Camera: `CopyFrom(Camera.main)`, add `HDAdditionalCameraData` and copy it from the main camera, `clearColorMode = Color`, `cullingMask = 1 << 31` (model on layer 31), `targetTexture`, `enabled = false`, `Render()` over several frames, then `ReadPixels`.
- Trajectory-style line: copy the `LineRenderer` of item 474's `RangedWeapon._trajectoryPathPrefab`. Set width with a constant `widthCurve` (1,1) + `widthMultiplier`; setting `startWidth` afterwards breaks it.
- Screenshots: `ScreenCapture.CaptureScreenshot(path)`. For a custom view create your own `Camera` with a higher `depth` and `cullingMask = Camera.main.cullingMask`.

- **Self-lit screen** (a gauge or monitor on a machine): a `Quad` with an `HDRP/Unlit` material, the picture in `_UnlitColorMap` and also in `_EmissiveColorMap` (keyword `_EMISSIVE_COLOR_MAP`), `_EmissiveColor = Color.white * 900`, `_EmissiveExposureWeight = 1`. Draw into a `Texture2D` (`FilterMode.Point`) with `SetPixels32` + `Apply(false)`, and only when what it shows changes. It reads in a dark cab and in daylight. Lit shaders such as the eye shader cannot emit (no `_EMISSIVE_COLOR` keyword): a glow needs an unlit HDR mesh.
- The fur shader's gloss property is `Smoothness` (no underscore, default 0.85). Lower it on a custom furry model or it sparkles.
- Photos with the real game render (sea, fog, exposure): a second `Camera` with `CopyFrom(Camera.main)`, a copied `HDAdditionalCameraData`, a higher `depth`, every `Canvas` disabled for the shot, then `ScreenCapture`. For close detail checks (eyes, a model's parts) render your own camera into a `RenderTexture` instead: the player's camera keeps landing inside fur or terrain.

## Localization

- 16 locales: `cs de en es fi fr it ja ko pl pt ru sv tr zh zh-Hant`. Current: `LocalizationSettings.SelectedLocale?.Identifier.Code`. Look up the exact code, then `code.Split('-')[0]`, then English.
- Titles set with `LocalizationTools.ItemsTable.AddEntry` must be set again when the language changes. Keep `_name` in English.
- **Setting `LocalizationSettings.SelectedLocale` writes a PlayerPref shared by every copy of the game on the PC** (`HKCU\Software\Endnight\SonsOfTheForest\selected-locale_h3890535593`). A test that switches language must switch it back and call `PlayerPrefs.Save()`.

## AI (Vail)

- Take control of an actor: prefix `VailActor.ChooseNextAction` → `__result = false; return false`. Before that: `InterruptCurrentAction`, `ClearActiveAction`, `SetCurrentState(State.World, false)`, `RemoveActorFromFamily`, `_alwaysRelevant = true` (or it despawns when far).
- With the brain off, `SetupMoveToWorld/Target` barely moves. Puppeteer it: `_goalRotation = LookRotation(dir)` + `Animator.SetFloat("Speed", 0.5 | 1)`; root motion moves it and it vaults small obstacles.
- Poses by bool: `Sit`, `Pray`, `IdleFidget`, `CatchBreath`, `InvestigateBush`, `EatFood`, `Attack` + `AttackType`. Clearing the bool doesn't cut the clip: `CrossFadeInFixedTime("idleAggressive", 0.3f, 0)`.
- Health: `DamageActor(d, preventDeath)` (negative heals; `preventDeath: true` never kills), `GetHealth()`, `ForceDeath()`. State: `GetState()._id == State.Stunned._id`. Status: `HasStatusEffect(StatusEffectType.Stun | KnockDown | Electrocute)`.
- `ClassId`: Cannibal 1, Creepy 2. Night spawns creepies that attack nearby actors.
- Kelvin/Virginia pick targets through `VailActor.IsValidStimuli(IStimuli)` (~2 calls/s); a postfix returning false for your actors makes them ignore them.
- Head look without patches: rotate the head bone (`C1:C_head0_SC`) in `GlobalEvents.OnLateUpdate`. Hand bone `C1:R_hand00_SC`.
- GPS: `GpsWorldActorLocators` / `SetActorGpsLocator(worldSimActor, true, iconIndex)`; icons in `GPSLocatorIcons._iconDataList`.
- Voices: `event:/mutants/mutant_jack/regular_male_01/regular_male_01_<idle_calm|feeding_on_meat|idle_praying|dying_to_recover|melee_attack|freakout>`.

## Kelvin, Virginia, grab bags and the tactipad

- Shoulder tap menu: `Sons.Gameplay.ShoulderTapActor` (`_interactElements`, `StartInteract`/`EndInteract`).
- Give items: child `GiveItemInteraction` = `GrabBag.ReceiveItemsInteractionTrigger`. Categories (`GrabBagCategory`): Ammo, Armour, Cooking, Food, ForStorage, Medicine, MeleeWeapons, MensClothing, Plants, Seeds, Throwables, Tinker, VirginiaClothing, VirginiaWeapons, HeadTrophies.
- A "give" bag on any object: clone `LocalPlayer/ControllerObjects/ReceiveItemsInteractionTrigger` while inactive, remove its collider, `_isLocalPlayer = false`, `_mustBeFacing = false`, `_vailActor`, filter `_validGrabBagCategories` and `_validGrabBagCategoriesForGameModes`. `BeginInteraction()` opens it (fails silently beyond `_maxInteractionDistance` = 3 m, so place the trigger ~1.2 m in front of the camera). Items arrive through `GiveItemsController.TryGiveNpcItemOfflineOrServer(VailActor, ItemInstance)` / `TryAddItem` (prefix them). End with `GiveItemsController.EndInteraction()` (`GrabBagController.Close()` does not end it) and deactivate the clone. It does not begin while `LocalPlayer.IsInMidAction`.
- Tactipad (`LocalPlayer.RobbyInteraction`): `CreatePadAndPenIfNeeded()`, `_tactiPad` (`Sons.Gui.RobbyWorldUi`): `ClearMenu`, `AddCarouselMenu(0)`, `AddMenuItem(0, i, text, -1)`, `SetOrderFinishedAction` + `GetSelection(0)`, `SetOrderCanceledAction`, `Show(true)`. Open: `ShowPadAndPen(true)`, `InputSystem.SetState(InputState.Menu, true)`, play the raise animation on the player and pad animators, and set the `fullBodyActions` layer weight to 1 (it is 0 outside Kelvin's use, which leaves the pad at the hip).

## Gardening

- Native planter: `StructureCraftingSystem.TryGetInstance(out sys)`, recipe `_id == 40` (PlanterFloor), `sys.PlaceStructureNode(...)` on the host. Each has one `GardenPlot`; players plant with `GardenPlot.TryAddItem(ItemInstance)`.
- Growth data `GardenPlot._validPlantData` (`_seedItemId`, `_timeToGrowGameDays`, `_harvestType`, `_grownPlantPrefab`). Fast-grow: `_growTimeSecondsRemaining = 0.5f`.
- Multiplayer: the host owns growth and syncs `_growTimeSecondsRemaining` every 5 s. A host calling `PlantSeed()` directly does not replicate; `TryAddItem` from a client does. `PickUp.Collect` runs on the harvesting player.
- `GardenPlot.Awake` and `Attached` both run in the same frame in multiplayer (only `Awake` in SP): guard by instance id.
- Seeds: 596 Aloe, 597 Arrowleaf, 598 Blackberry, 599 Blueberry, 600 Devil's club, 601 Fireweed, 602 Guarana, 603 Horsetail, 604 Salmonberry, 605 Chicory, 606 Yarrow, 724 Twinberry, 725 Snowberry; mushrooms 397–400. Winter pauses growth on every planter.
- Shovel: `ShovelAnimController.TryDig(...)` on click, `CreateTerrainDigHole(GameObject, ref Vector3, ref Quaternion)` on impact (prefix false cancels the hole).

## Cooking pot

Item 517, `CookingPotController`:
- `OnActivated` is not called on equip; `UpdateStewVisuals()` and `ModuleRefreshed` are. Cache the held instance in an `UpdateStewVisuals` postfix filtered with `transform.IsChildOf(LocalPlayer.Transform)`.
- Liquid: `_module` (`Sons.Inventory.VolumeContainerItemInstanceModule`: `CurrentVolume`, `MaxVolume`, `SetContents(float, StatRecipe)`, `SetContentsFromFactor`, `Empty(float)`), `_fullVolumeHeight` 0.15 / `_emptyVolumeHeight` 0 in pot space.
- Left click doesn't reliably reach `OnTryDrink`; read `PrimaryAction.IsPressed()` while your pot is held and prefix `OnTryDrink`, `PlayerRefillContainerAction.RefillContainer` and `OnDumpOut` to replace them. Call `OnDumpOut(new InputAction.CallbackContext())`, not `default`.
- Native dump: `_playerAnimator.SetBool("EmptyItem", true)` + `FpCharacter.SetIsInMidAction(true)`; the clip lasts ~2.46 s and resets itself. Vanilla empties the pot ~2.1 s in.
- That animation plays `event:/SotF Events/player sounds/Cooking/cooking_Pot_WaterEmpty` (~2.5 s) by itself. If you reuse it to dump something that isn't water, stop the new instances of that event (see [Sound](#sound)).
- What's in the pot: `_module.Recipe` (`StatRecipe`, null when empty). Water is `CleanWater` or `DirtyWaterStatRecipe` (check `Recipe.name`).
- `OnDumpOut` fires on the button press. To tell a tap from a hold, start a coroutine there that waits ~0.25–0.3 s while `SecondaryAction.IsPressed()`.

## Vehicles and world props

- Most big story props (excavators, boats, yachts, trailers, golf cart wrecks) live in the scene `SonsStorySpots`, as roots or under group objects (`Excavators`, `Yachts`). They are not static-batched: moving the placeholder moves model and colliders together.
- Streamed props load their model through `Endnight.Rendering.AssetReferenceRenderable` on the placeholder. Far ones are switched off by a `Sons.DistanceActivatedGroup`; remove your GameObject from its `_targetGameObjects` list to keep it alive while you drive it away.
- Pivots lie: a yacht's root is ~250 m from its hull. Use a child that sits on the model (`YachtDistanceLOD`) for position and bounds.
- Some props start wedged in merged rock colliders (`MergedCollisionPartNNN`) or with a buried keel. Ignore the colliders touched where you found the prop until it is clear of that spot.
- Models that look articulated often are: the excavator is `...BottomAMeshLOD0` > `MainExcavatorMeshLOD0` > `BoomMeshLOD0` > `ArmMeshLOD0`, while cab interior, lamps and collision are siblings of the main mesh, so rotate every non-"Bottom" child about the main mesh's local position. Parts that are one fused mesh (a yacht's two steering wheels, track belts) cannot move: hide that renderer and draw procedural replacements.
- A kinematic rig is far easier to sync than physics: keep your own position, yaw and speed, and set the transform. **Keep the heading in a yaw field**: deriving it from a tilted object's `eulerAngles` every frame drifts and flips.
- Trees: only the host fells them (`TreeSwapper.InstantCutForceFall`); the game syncs the fall. A felled tree bursts into 100+ physics pieces: budget how many your feature fells ([08](08-performance.md)).
- Terrain holes: the shovel's `CreateTerrainDigHole` only works through the held shovel's own controller. The `ShovelAnimController` you can find from a mod is a prefab asset, and holes made through it land at the world origin. Building dig nodes by hand (`SetPositionNormal`, `RegisterLocation`, `AddToClusters`) was discarded by the game. Treat digging from a mod as not possible.
- There is no gasoline item in the game. Joyride uses vodka (414) as fuel.

## Seats, poses and hand IK

- Player sitting poses are animator bools: `DrivingGolfCart`, `PassengerGolfCart`, `sittingBool`, `couchBool`. They only show with the `fullBodyActions` layer weight at 1, set every `LateUpdate`. `sittingBool`/`couchBool` only hold while the player is grounded; on a moving seat use the golf cart poses. Hips sit ~0.86 m (cart poses, feet 0.37 m) or ~0.66 m (`sittingBool`) above the root.
- **Steady seated camera**: if you put the player on a moving seat every frame while physics still pulls it down, the camera shakes and sinks. While seated, hold the body: `FpCharacter.SetDisabledGravity(true)`, `fallShakeBlock = true`, and on the player's `Rigidbody` zero the velocity, set `isKinematic = true` and `interpolation = None` (restore all of it when the player gets off).
- Kelvin and Virginia: the `SitChair` bool plus holding their brain (prefix `ChooseNextAction`). Their root is at their feet: seat them ~0.57 m above the player's seat root.
- Hands on controls: `IkTargetsController` is on a **child** of the player (`TryFindFor` on the root fails). `BeginHandIK(0, 0.3f, Vector3.zero, Quaternion.identity, right, true, 1, grip)` plus `SetLeftElbowTarget` / `SetRightElbowTarget`. The game drops the IK whenever it likes: re-assert it about twice a second, and compare the current grip with yours by `.Pointer` (an Il2Cpp wrapper `!=` is always true, which re-grabs every time).

## Actors: hiding bodies, hitboxes and ragdolls

- Hide an actor's body without fighting LOD, culling or the death ragdoll: set `Renderer.forceRenderingOff` on every renderer. Nothing in the game touches that flag.
- Actor bodies are **pooled**. Restore a hidden body only once the game has taken it back (inactive, destroyed, or a new world `UniqueId` / Bolt id); restoring earlier shows the actor on clients and on corpses.
- `InstantSpawnActor` snaps to the navmesh: you cannot spawn a body out of sight under the ground.
- Hits on a custom model: **move the actor's own `DamageNode` objects** (`headCollision`, `BodyCollision`, ...) onto your model's bones, and put them back on release. DamageNodes you create yourself get melee hits but no bullets: bullets need the game's `BallisticObject` and its node map. Damage still arrives through the actor's `ServerProcessImpact` on the host. `IImpactData.IsPlayer` reads false in node callbacks, so don't filter on it.
- Never `SetRagdoll(true)` a living Kelvin or Virginia: `IsDead()` stays true for good. Carry them whole with their trigger colliders muted instead.
- The game's ragdolls can be thrown: the real bones are the non-kinematic **active** rigidbodies; the hitboxes are kinematic and some idle at the origin. The deer ragdoll spawns far away, so move it first.

## Useful ids

Vodka 414, Resin 390, Stick 392, Rock 393, Rope 403, Bone 405, CircuitBoard 416, Wire 418, DuctTape 419, Raw meat 433, Fish 436, CraftedClub 477, SeveredHead 482, Shovel 485, CookingPot 517, GolfBall 524, TechMesh 553, SolarPanel 634, LightBulb 635, Stone 640, DeerHead 651, GolfCartBattery 661, Pickaxe 663, Log 78, DeerHide 472, CraftedSpear 474, CraftedBow 443, Tactical axe 379. `ItemTools.Identifiers` in the SDK has named constants for every vanilla item. Recipes: Bone Chair 25, PlanterFloor 40, LegLamp 85.
