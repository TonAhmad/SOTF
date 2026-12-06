# 03. RedLoader / SonsSdk API

Signatures below were read from the decompiled `SonsSdk.dll` / `RedLoader.dll` of 0.8.6 or dumped with TypeDump. Items marked *(not exercised)* exist with that signature but were not used in a shipped mod.

## SonsMod lifecycle

```csharp
public class MyMod : SonsMod
{
    public MyMod()
    {
        HarmonyPatchAll = true;
    }

    protected override void OnInitializeMod() { }
    protected override void OnSdkInitialized() { }
    protected override void OnGameStart() { }
    protected override void OnSonsSceneInitialized(ESonsScene scene) { }
}
```

| Callback | When | Use it for |
|---|---|---|
| constructor | mod load | flags: `HarmonyPatchAll = true`, assign `OnUpdateCallback` etc. |
| `OnInitializeMod()` | early, no game objects yet | config entries |
| `OnSdkInitialized()` | **once**, when the SDK is ready on the title screen. **Not called on a dedicated server** | register items, sounds, saves, packets, UI |
| `OnGameStart()` | **every** time a world is loaded, the player exists | per-session setup that needs `LocalPlayer` |
| `OnSonsSceneInitialized(ESonsScene)` | each Sons scene (`Title`, `Loading`, `Game`) | reset state on `Title` |
| `OnSceneWasLoaded/Initialized/Unloaded(int, string)` | raw Unity scenes | rarely needed |

`HarmonyPatchAll = true` applies every `[HarmonyPatch]` class in the assembly.

Loops: assign in the constructor `OnUpdateCallback`, `OnLateUpdateCallback`, `OnFixedUpdateCallback`, `OnGUICallback`, or subscribe from anywhere:

```csharp
GlobalEvents.OnUpdate.Subscribe(Tick);
GlobalEvents.OnLateUpdate.Subscribe(Late);
GlobalEvents.OnUpdate.Unsubscribe(Tick);
```

`RedLoader.GlobalEvents` also has `OnFixedUpdate`, `OnGUI`, `OnApplicationQuit`, `OnSceneWasLoaded`... `Subscribe(action, priority, unsubscribeOnFirstInvocation)` (priority and the flag are optional).

Receiver interfaces (namespace `SonsSdk.Attributes`): implement them on the mod class and RedLoader subscribes them for you.

| Interface | Method | Fires |
|---|---|---|
| `IOnUpdateReceiver` | `OnUpdate()` | every frame (`GlobalEvents.OnUpdate`) |
| `IOnInWorldUpdateReceiver` | `OnInWorldUpdate()` | every frame **only while `LocalPlayer.IsInWorld`** |
| `IOnAfterSpawnReceiver` | `OnAfterSpawn()` | after the player spawns |
| `IOnGameActivatedReceiver` | `OnGameActivated()` | when the game world is activated |
| `IOnBeforeLoadSaveReceiver` | `OnBeforeLoadSave()` | prefix of `SaveGameManager.Load` |
| `IOnAfterLoadSaveReceiver` | `OnAfterLoadSave()` | postfix of `SaveGameManager.Load` |

`OnWorldUpdatedCallback` (field) is obsolete; use `IOnInWorldUpdateReceiver`.

**`IsInWorld` is false** in the inventory, the blueprint book, menus, cutscenes (the intro takes ~45 s), and after death. Logic that must keep running (power, links, timers) belongs in `GlobalEvents.OnUpdate`, with your own cheap guards.

### SdkEvents (`SonsSdk.SdkEvents`)

`OnGameStart`, `OnSdkInitialized`, `OnSdkLateInitialized`, `OnInWorldUpdate`, `OnAfterSpawn`, `OnItemPickup` (`ItemInstanceAndCount`), `OnItemCrafted` (`int` id), `OnItemConsumed` (`ItemInstance`), `OnArmorEquipped`, `BeforeLoadSave`, `AfterLoadSave`, `BeforeSaveLoading`, `AfterSaveLoading` (`bool savePlayerOnly`), `OnGameActivated`, `OnWorldSimActorAdded/Removed` (`WorldSimActor`), `OnSonsSceneInitialized` (`ESonsScene`), `OnWorldExited`, `OnPauseMenuAvailable/Opened/Closed` (`PauseMenu`), `OnCheatsEnabledChanged` (`bool`).

Naming trap, verified in the decompiled source:
- `BeforeLoadSave` / `AfterLoadSave` wrap **loading** (`SaveGameManager.Load`).
- `BeforeSaveLoading` / `AfterSaveLoading` wrap **saving** (`SaveGameManager.Save`). In 0.8.6 both are Harmony **prefixes**, so `AfterSaveLoading` also fires before the save is written.

### Dedicated server

`OnSdkInitialized` never runs on a dedicated server (there is no title scene). Put registration in an idempotent `Setup()` and call it from `OnSdkInitialized`, `OnBeforeLoadSave` and `OnGameStart` (see `templates/MyMod.cs`). `LoaderEnvironment.IsDedicatedServer` tells you where you are. The manifest needs `"platform": "Universal"` (or `Server`) to load there.

## Logging and commands

```csharp
RLog.Msg("text"); RLog.Warning("text"); RLog.Error("text");
Log("text");
SonsTools.ShowMessage("text", 3f);
```

- `RLog` writes to `_RedLoader/Latest.log` (and the console if open). Prefix your lines (`[MyMod]`) so they are easy to grep.
- `SonsTools.ShowMessage` is a HUD toast and is **not** logged. Don't use it for player feedback in a finished mod (see [10-quality-and-design](10-quality-and-design.md)).
- Debug command for the F1 console:

```csharp
[DebugCommand("mymod")]
static void Command(string args) => RLog.Msg("[MyMod] " + args);
```

The method **must be `static`**: RedLoader invokes it with a null instance. Namespace `SonsSdk.Attributes`. `RegisterCommand(string, Func<string, bool>)` is the non-attribute variant.

The console is usable in single player. In multiplayer it is blocked unless cheats are enabled (`OnCheatsEnabledChanged`). Built-in SDK commands include `xfreecam`, `togglegrass`, `noforest`, `clearpickups`, `getsaveid`, `dump`, `placestructure`, `finishblueprints`, `cancelblueprints`.

`[ModPanelAction("Label")]` on an instance method `(SBgButtonOptions)` adds a button to your mod's panel in the MODS menu *(not exercised)*.

## Paths

`RedLoader.Utils.LoaderEnvironment`: `GameRootDirectory`, `ModsDirectory`, `LibsDirectory`, `UserDataDirectory`, `ScriptDirectory`, `IsDedicatedServer`, `RedloaderVersion`. `SonsMod.DataPath` is the mod's data folder (`Mods/<Name>/`, where `[AssetBundle]` files are read from).

## Config

```csharp
public static class Config
{
    public static ConfigCategory Category;
    public static ConfigEntry<bool> Enabled;
    public static ConfigEntry<float> Range;
    public static KeybindConfigEntry Key;

    public static void Init()
    {
        Category = ConfigSystem.CreateFileCategory("MyMod", "My Mod", "MyMod.cfg");
        Enabled = Category.CreateEntry("enabled", true, "Enabled", "Turns the mod on or off.");
        Range = Category.CreateEntry("range", 10f, "Range", "Meters.");
        Range.SetRange(1f, 50f);
        Key = Category.CreateKeybindEntry("key", EInputKey.j, "Open", "Opens the window.");
    }
}
```

Call `Config.Init()` from `OnInitializeMod`, then in `OnSdkInitialized`:

```csharp
SettingsRegistry.CreateSettings(this, null, typeof(Config));
Config.Key.Notify(OnKeyPressed);
```

- Files go to `UserData/MyMod.cfg` (TOML).
- `SettingsRegistry` (namespace `SUI`) builds the settings page in the MODS menu for `ConfigEntry<float|int|bool|string|Color>` fields and keybinds. Overloads take `changesNeedRestart` and an `Action` called when the page closes. Attributes `SettingsUiHeader`, `SettingsUiIgnore`, `SettingsUiInclude`, `SettingsUiSpacing`, `SettingsUiMode` tune the page.
- `ConfigEntry<T>.Value`, `.DefaultValue`, `.OnValueChanged` (event with old and new value). `ConfigSystem.Save()` writes all files.
- `CreateKeybindEntry(id, EInputKey key, name, desc)` and `KeybindConfigEntry.Notify(Action performed, Action released = null)` exist with these signatures and are used by the docs/tutorials. *(not exercised in the reference mods: they read the game's own `InputMapping` actions instead, see [04](04-game-api-cookbook.md#input))*

## Saving mod data

```csharp
public class MyMod : SonsMod, ICustomSaveable<MyMod.Data>
{
    public class Data { public int Version = 1; public List<float> Values = new(); }
    public string Name => "MyMod";
    public bool IncludeInPlayerSave => false;
    public Data Save() => _state;
    public void Load(Data data) { if (BoltNetwork.isClient) return; _state = data ?? new Data(); }
}
```

- Register once with `SonsSaveTools.Register(this)`. It uses `Dictionary.Add` keyed by `Name`, so **registering twice throws**: guard it.
- Data is JSON (`LoaderUtils.JsonSerialize`, a Newtonsoft fork) inside the save's `SaveData.zip` as `ModSaveData.json`. Store plain types (floats, ints, strings, lists, nested classes), not Unity objects. Add a `Version` field so you can migrate later.
- `Load` is only called when the save contains data for your `Name`. **Reset your state** when you go back to the title screen (`OnSonsSceneInitialized(ESonsScene.Title)`), or data from the last world leaks into a new game.
- **Coop clients have their own save** (`SaveGameType.MultiplayerClient`). It serializes every `ICustomSaveable`, even with `IncludeInPlayerSave => false`, and loads them again on join while `BoltNetwork.isClient` is already true. Host-owned world data must **skip `Load` on clients**, or the client spawns stale duplicates.

## Command line and boot file (verified in `SdkEntryPoint`)

- `--savegame <id>` loads single player save slot `<id>` as soon as the SDK is initialized. The fastest way into a world for tests.
- `--sdk.loadintomain` loads a new world without a save. It works on 0.8.6 even though the string is not in the loader dlls. It was not faster than `--savegame` (122 s vs 78 s to `OnGameStart`).
- `<GameDir>/boot.txt`: each line is sent as a console command on every `OnGameStart`.

## SDK tools (verified signatures)

### ItemTools (`SonsSdk.ItemTools`)

```csharp
ItemData CreateAndRegisterItem(int id, string name, int maxAmount = 10, Texture2D icon = null, string description = null)
void RegisterItem(ItemData item, bool autoTranslationEntry = true)
bool IsItemRegistered(int id)
Transform GetHeldPrefab(int id); Transform GetPickupPrefab(int id); Transform GetPropPrefab(int id)
(Texture icon, Texture outline) GetIcon(int id)
GetInventoryLayoutItemGroup(int id); GetIngredientLayoutItemGroup(int id); GetCraftingResultLayoutItemGroup(int id)
GetCraftingRecipe(int id)
```

- `new ItemTools.ItemBuilder(GameObject prefab, ItemData item, bool isOneToOne = false)` with `.AddInventoryItem(params Vector3[] positions)`, `.AddIngredientItem(params Vector3[])`, `.AddCraftingResultItem(params Vector3[])`, `.SetupHeld(Vector3? pos = null, Quaternion? rot = null)` *(parameter types inferred)*, `.SetupPickup(GameObject)`, `.SetGroupName(string)`, and `.Recipe` (a `RecipeBuilder` that already has the item as result).
- `new ItemTools.RecipeBuilder().AddIngredient(int id, int count, bool isReusable = false).AddResult(int id).Animation(ItemTools.CraftAnimations.CraftedClub).BuildAndAdd()`; `BuildRecipe()` returns the recipe without adding it. Animations: `CraftedAxe`, `CraftedClub`, `CraftedSpear`.
- `ItemTools.Identifiers` has constants (`BlueprintBook`, `DeerHide`...).
- Items must be registered in `OnSdkInitialized` **and** again in `BeforeLoadSave`, see [04](04-game-api-cookbook.md#items).
- **0.8.6 bug:** `ItemBuilder.AddInventoryItem` adds a `CustomItemRenderable` (injected class) whose inherited `UnityEvent`s get freed by the IL2CPP GC, then the game crashes natively when the inventory opens (`UnityEventBase.PrepareInvoke/AddCall`). Fix: assign `__onRenderableLoaded_k__BackingField` and `__onRenderableUnloaded_k__BackingField` with new events that you keep in a static list. See [05](05-il2cpp-gotchas.md).

### SoundTools

```csharp
SoundTools.RegisterSound(string id, string filepath, bool use3d = false)
SoundTools.RegisterSound(string id, byte[] data, bool use3d = false)
SoundTools.PlaySound(string id, float? volume = null, float? pitch = null)
SoundTools.PlaySound(string id, Vector3 pos, float? maxDist = null, float? volume = null, float? pitch = null)
SoundTools.LoadBank(...); SoundTools.SetupRedirect(string src, string dst); SoundTools.BindSound(GameObject go, string id)
```

Register in `OnSdkInitialized`. For the game's own sounds use FMOD directly ([04](04-game-api-cookbook.md#sound)).

### SonsTools

`ShowMessage(msg, duration = 3)`, `MenuMode(bool)`, `GetPositionInFrontOfPlayer(dist[, height])`, `GetPlayerDistance(...)`, `IsPlayerInDistance(...)`, `TryGetSaveGameIds(out List<uint>, SaveGameType = SinglePlayer)`, `GetLatestSaveGameId(...)`, `ShowMessageBox(title, message)`, `CastToTerrain(...)`, `GetSteamId()`.

### SonsUiTools (native interaction icons)

`AddLinkUi(GameObject go, string id, float distance = 15, bool refresh = false)` and `CreateLinkUi(Transform parent, string id, float distance = 15, bool refresh = false)`. Pass `refresh: true`, otherwise the id arrives after `OnEnable` and nothing shows. Ids: [04](04-game-api-cookbook.md#native-interaction-icons-linkui).

### LocalizationTools

Tables (`StringTable`): `ItemsTable`, `BindingsTable`, `BlueprintBookTable`, `CookingTable`, `HintsTable`, `MenusTable`, `MenuTooltipsTable`, `RobbyTable`, `ScreenPromptsTable`, `SettingsTooltipsTable`, `SubtitlesTable`, `TutorialsTable`. `LocalizationTools.ItemsTable.AddEntry(key, text)`.

### AssetLoaders

`LoadTextureFromAssembly(Assembly asm, string resourcePath)`, `LoadTexture(byte[])`, `LoadTexture(string path)`, `LoadBundleFromAssembly(asm, name)`, `LoadDataFromAssembly(asm, name)`, `LoadAsset<T>(name)`, `LoadPrefab(name)`, `InstantiatePrefab(name)`, `PrintAllAddressables()`. Set `hideFlags = HideFlags.HideAndDontSave` on textures you keep.

AssetBundles: `[AssetBundle("file")]` on a static class with `[AssetReference("PrefabName")] public static GameObject X { get; set; }`, bundle file in the mod folder. If a bundle model renders black, set `renderer.material.shader = Shader.Find("Sons/HDRPLit")` *(from the community tutorial, not verified)*.

### Networking and entities

`SonsSdk.Networking.Packets` (custom packets), `EntityManager.RegisterPrefab(BoltEntity | GameObject, serializer = null)` / `UnregisterPrefab`, `NetUtils`, `BoltFactories`. See [07-multiplayer](07-multiplayer.md).

### Blueprints

`SonsSdk.Building.CustomBlueprintManager`: `SetupObjectAsCraftingNode(new ScrewStructureRegistration(prefab, recipeId, name))`, `CreateBookPage(recipe, null, texture)`, `OnCraftingNodeCreated` event, `GetProcessedRecipes()`. See [04](04-game-api-cookbook.md#custom-blueprint-structures) and the crash pin in [05](05-il2cpp-gotchas.md).

### SUI (UI toolkit)

`using static SUI.SUI;` gives a fluent builder (`SPanel`, `SLabel`, `SMenuButton`, `.Text()`, `.Notify()`...). Panels:

```csharp
SPanelOptions RegisterNewPanel(string id, bool enableInput = false, <nullable key> toggleKey = null)
SPanelOptions RegisterNewPanel(string id, Transform parent, bool enableInput = false, <nullable key> toggleKey = null)
bool TogglePanel(string id); SPanelOptions TogglePanel(string id, bool show); SPanelOptions GetPanel(string id)
SUI.SUIViewport (Canvas); SUI.AddButtonToTitleMenu(Func<...> generator, string id, int index)
```

`RegisterNewPanel(id, true)` has an input-lock bug: read [04](04-game-api-cookbook.md#ui) before using it. The community tutorial chapter 6 covers the builder syntax.
