# 06. Finding your way around the game code

The interop dlls in `<GameDir>/_RedLoader/Game` hold **signatures only**. Method bodies are stubs that call into native code (`il2cpp_runtime_invoke`); the real logic lives in `GameAssembly.dll`. So you learn the game from names, fields, attributes and runtime observation, not from decompiled logic.

Rule: **never cite or call an API you have not seen in a dump or in the running game.** Names that "sound right" are often wrong (`LocalPlayer` lives in `TheForest.Utils`, not `Sons`; the cooking pot's module type is `Sons.Inventory.VolumeContainerItemInstanceModule`).

## 1. Static: signatures

### TypeDump (in this skill)

[`scripts/TypeDump`](../scripts/TypeDump) is a tiny dnlib program. Build once: `dotnet build -c Release scripts/TypeDump`.

```
TD="dotnet scripts/TypeDump/bin/Release/net6.0/TypeDump.dll"
G="$GAME/_RedLoader/Game"
$TD "$G/Sons.dll" PlayerInventory LocalPlayer      members (methods with parameter names, properties, fields) of these types
$TD "$G/Sons.dll" -f Cooking                       types and fields whose name contains "Cooking"
$TD "$G/Sons.dll" -m TryAddIngredient              methods whose name contains it, with their type
$TD "$GAME/_RedLoader/net6/SonsSdk.dll" -il ItemBuilder.SetupPickup   IL of managed methods (useful for the SDK, not for game stubs)
```

Type names are matched by simple name (`PlayerInventory`, not the full name). Enums print their values.

Which dll? Most gameplay is in `Sons.dll`; also look in `Sons.Item`, `Sons.Construction`, `Sons.Gui`, `Sons.Electricity`, `Sons.Atmosphere`, `Sons.Weapon`, `Sons.Physics`, `Sons.Ai.Vail`, `Sons.Multiplayer`, `Endnight`, `bolt`. Loop over them with `-f` when you don't know (one dll at a time; each load takes a second or two). See the table in [02](02-project-setup.md#references).

### dnSpyEx / ILSpy

- dnSpyEx (GUI) to browse namespaces and see attributes. Open the `_RedLoader/Game` dlls.
- `ilspycmd -t <Full.Type.Name> -r "$G" "$G/Sons.dll"` decompiles one type of the interop (signatures + stubs + attributes).
- `ilspycmd -p -o out "$GAME/_RedLoader/net6/SonsSdk.dll"` decompiles the SDK into a project. **The SDK and RedLoader are managed code**: read them to learn exactly what an SDK helper does (event timing, what `ItemBuilder` clones, which hooks the SDK patches). Many facts in this skill were found that way.

### Attributes that tell you about native code

Il2CppInterop adds two attributes to every method:

```csharp
[CallerCount(0)]
[CachedScanResults(RefRangeStart = 0, RefRangeEnd = 0, XrefRangeStart = 125457, XrefRangeEnd = 125467, ...)]
public unsafe void CheckStructureImpact(Collider other)
```

`CallerCount` is the number of direct native call sites found. **`CallerCount(0)` is a warning sign**: the method may be inlined everywhere (a Harmony patch will never fire), or only called virtually, by a delegate/UnityEvent, or by Unity messages. `weaponInfo.CheckStructureImpact` has `CallerCount(0)` and indeed patching it does nothing. Check it before you build a feature on a patch, then confirm with a log line in the running game.

### Naming conventions in the interop

| You see | Meaning |
|---|---|
| `_field` property | a private field of the game class, readable and writable |
| `Name_k__BackingField` / `_Name_k__BackingField` | auto-property backing field |
| `NativeMethodInfoPtr_X_Private_...` | interop plumbing, ignore |
| `Sons_Save_ISaveGameSerializer_<...>_OnDeserialize` | explicit interface implementation; patch it by this string name |
| `<Method>d__12` nested types | compiled coroutines/iterators |
| `Il2CppSystem.*` types | the game's copy of the BCL (different from `System.*`) |

## 2. Dynamic: the running game

### UnityExplorer

UnityExplorer_Sons 4.9.4 (see [01](01-prerequisites.md#tools)): F7 toggles it. Scene explorer (including `DontDestroyOnLoad`), inspector with live field editing, C# console, method hooks, freecam. Use it to:

- find the object hierarchy of a prefab or structure (which child has the collider, the renderer, the `BoltEntity`),
- read field values to learn what they mean (`_startDisabled`, `_activeRadius`, layers),
- try a call before writing code.

Remove it from `Mods/` when you are done and never depend on it.

### Probes and the live bridge

When you need to know *when* something runs or *what* a value is during an action, write a probe: a small test mod or a live script that patches the method with a logging postfix, runs the action, and prints the result. See [09-testing](09-testing.md). Typical questions a probe answers in minutes:

- Is this method called at all? (inlining, wrong overload)
- Which of `Awake`, `Start`, `OnEnable`, `Attached` runs first, and how many times (single player vs multiplayer)?
- What does the game pass to it (log arguments)?
- What is the object's hierarchy after the async model load?

### Built-in console and SDK commands

F1 opens the console (needs cheats in multiplayer). Useful SDK commands: `dump items|characters|prefabs` (writes `<arg>.txt` into the working directory, normally `<GameDir>`), `dumpboltserializers`, `getsaveid`, `xfreecam`, `togglegrass`, `noforest`, `clearpickups`, `gotopickup`, `placestructure`, `finishblueprints`, `cancelblueprints`, `playcutscene`, `aighostplayer`, `saveconsolepos`, `virginiasentiment`, `virginiavisit`. Vanilla commands are methods on `TheForest.DebugConsole` with a leading underscore (`_godmode`, `_setTimeOfDay`, `_gotoCoords`, `_freecamera`); call them from code with `DebugConsole.Instance._x("args")`.

## 3. Data you can enumerate

| What | How |
|---|---|
| Items | `ItemDatabaseManager.Items` / `ItemById(id)`; `SonsSdk.ItemTools.Identifiers` has named constants |
| Recipes | `CraftingSystem._recipeDatabase._recipes` (craft), `StructureCraftingSystem` recipes (blueprints), `CustomBlueprintManager.GetProcessedRecipes()` |
| FMOD events | `FMOD_StudioSystem.DumpAllEvents()` or `System.getBankList` → `getEventList` → `getPath` ([04](04-game-api-cookbook.md#sound)) |
| Addressables | `AssetLoaders.PrintAllAddressables()` |
| Localization keys | `LocalizationTools.*Table` (string tables: Items, Menus, Hints...) |
| Interaction icon ids | `UiManager._instance._elements` |
| Bolt prefabs / serializers | `dumpboltserializers`, `BoltFactories`, `Bolt.PrefabDatabase` |
| Locales | `StreamingAssets/aa/catalog.json` |
| Audio sample names | FMOD banks in `StreamingAssets/*.bank` (FSB5 inside; a tool like vgmstream can list them) |
| Your mod's save data | `ModSaveData.json` inside the save slot's `SaveData.zip` |

Don't run `Resources.FindObjectsOfTypeAll<Object>()`: it creates wrappers for ~2.3 million objects and can exhaust memory. Ask for a specific type.

## 4. Other mods

- Read other mods' public API by referencing their dll from `Mods/` (`Private=false`) or by decompiling them with ilspycmd. Respect their licenses.
- To find a type of another mod at runtime use `AppDomain.CurrentDomain.GetAssemblies()` ([05](05-il2cpp-gotchas.md#finding-types-at-runtime)).

## 5. Write it down

Keep a running notes file in your project with every verified fact (type, field, what it does, how you checked). It is the cheapest insurance against repeating an hour of probing, and it is how this skill was built.
