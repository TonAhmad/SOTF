# 05. Il2Cpp interop, Harmony and known traps

The game is IL2CPP: its code is native and you talk to it through generated C# wrappers (Il2CppInterop, in `_RedLoader/Game`). Most "it compiles but crashes" bugs come from forgetting that.

## How the wrappers behave

- Every game object you hold is a **managed wrapper around a native pointer**. `GetComponent`, `Transform.Find`, `transform.root`, list indexers... return a **new wrapper on every call**.
  - `==` between two wrappers of the same object may be false. `List<Transform>.Contains`, `HashSet<T>`, dictionary keys, `Distinct()` compare wrappers, not objects. Key by `GetInstanceID()` or compare `.Pointer`.
  - Unity's overloaded `==` on `UnityEngine.Object` still works for null/destroyed checks (`go == null`). Use it rather than `is null` or `?.` on Unity objects: a destroyed object is not a C# null.
- Casting: `obj.TryCast<T>()` (null if it isn't a `T`) and `obj.Cast<T>()` (throws). C# `is`/`as` only see the wrapper's declared type, so a `Component` that is natively an `ItemRenderable` needs `TryCast<ItemRenderable>()`.
- Private fields of game classes are exposed as public properties with the same name (`_itemsMap`, `_recipeDatabase`). Auto-properties appear as `Name_k__BackingField` / `_Name_k__BackingField`.
- Compiler-generated method names are kept: e.g. explicit interface implementations look like `Sons_Save_ISaveGameSerializer_..._OnDeserialize`. Patch them by string name ([below](#harmony)).
- Collections from the game are `Il2CppSystem.Collections.Generic.List<T>` / `Dictionary<K,V>`, arrays are `Il2CppReferenceArray<T>` / `Il2CppStructArray<T>`. `foreach` works; LINQ needs a copy (`for` + add to a `System.Collections.Generic.List`).
- Each interop call costs about **1 µs**. Hot code that touches `ItemData`, transforms or components in loops must cache what it derives ([08](08-performance.md)).
- Il2Cpp structs: `default(X)` gives a wrapper over nothing and NREs when the game reads it. Use `new X()` (`new InputAction.CallbackContext()`, `new ScriptableRenderContext()`...).

## Delegates and events

- Most game and Unity events want Il2Cpp delegate types. Cast a lambda or method group to the wrapper type and the interop converts it:

```csharp
button.onClick.AddListener((UnityEngine.Events.UnityAction)OnClick);
node.RegisterImpactCallback((Action<IImpactSender, IImpactData>)OnImpact);
Keyboard.current.add_onTextInput((Il2CppSystem.Action<char>)OnChar);
```

- When there is no implicit conversion (generic Il2Cpp `Action<...>` with Il2Cpp collection arguments), use `DelegateSupport.ConvertDelegate<TIl2CppDelegate>(managedDelegate)` and keep the result in a static field so it stays alive.
- C# events of game and Unity classes are exposed as `add_X` / `remove_X` methods (`Keyboard.current.add_onTextInput`, `RenderPipelineManager.add_beginContextRendering`).
- Some Unity APIs are stripped from the native build but still appear in the interop dlls (`Application.add_onBeforeRender`, `Physics.SphereCastAll`). Calling one throws `NotSupportedException: Method unstripping failed`. Wrap first use in try/catch and use an alternative ([04](04-game-api-cookbook.md#rendering-and-materials)).

## Coroutines

RedLoader runs managed `IEnumerator`s on a global behaviour:

```csharp
using RedLoader;
IEnumerator Later() { yield return null; yield return new WaitForSeconds(1f); DoIt(); }
var token = Later().RunCoro();
token.Stop();
```

`yield return null` waits one frame, `WaitForSeconds` works. Coroutines are the usual way to "wait a frame" after placing or instantiating something.

## Injected classes (ClassInjector)

You can register your own `MonoBehaviour` (`ClassInjector.RegisterTypeInIl2Cpp<T>()`, constructor `public T(IntPtr ptr) : base(ptr) {}`), and the SDK does so internally. Prefer not to:

- **Injected classes have no GC descriptor.** Native references held only by an injected object (a field, an `Il2CppReferenceField`, inherited `UnityEvent`s) are invisible to the IL2CPP garbage collector. After a few GCs the referenced object is freed and the next use is a native crash, minutes into a session. Two such bugs exist in SonsSdk 0.8.6 and both have workarounds:
  1. `CustomBlueprintManager.SetupObjectAsCraftingNode` adds `PrefabComponentEnabler`: pin `ComponentsToEnable.Get()` in a static list ([04](04-game-api-cookbook.md#custom-blueprint-structures)). Symptom: Unity asks for ~42 GB (`TempOverflow`) when a structure is placed, then the game dies.
  2. `ItemBuilder.AddInventoryItem` adds `CustomItemRenderable`, whose `UnityEvent`s get freed: crash in `UnityEventBase.PrepareInvoke/AddCall` when the inventory opens. Fix: assign new events to `__onRenderableLoaded_k__BackingField` and `__onRenderableUnloaded_k__BackingField` and keep them in a static list. Reproduce with `Il2CppSystem.GC.Collect()` then `LocalPlayer.Inventory.Open()`.
- The safer pattern is plain C# classes driven by `GlobalEvents.OnUpdate` / receivers, holding game objects in static lists, with Harmony hooks to learn when objects appear.
- Keeping a managed wrapper alive in a static collection keeps its native object alive (the wrapper holds a GC handle). That is how both fixes above work.

## Harmony

RedLoader ships HarmonyX. Set `HarmonyPatchAll = true` in the mod constructor to apply every `[HarmonyPatch]` class in the assembly when the mod registers.

```csharp
[HarmonyPatch(typeof(ScrewStructureDestruction), nameof(ScrewStructureDestruction.DestroyStructure))]
static class OnDestroy
{
    static void Prefix(ScrewStructureDestruction __instance) { }
}

[HarmonyPatch(typeof(ScrewStructureManager), "Sons_Save_ISaveGameSerializer_Sons_Crafting_Structures_ScrewStructureManager_ScrewStructuresData__OnDeserialize")]
static class BeforeStructuresLoad
{
    static void Prefix() => Setup();
}
```

- Prefix returning `bool`: `false` skips the original. Set `__result` to choose the return value.
- Postfix with `ref T __result` changes the result. `__instance` and arguments by name work as usual. Read game fields through the wrapper properties (`__instance._field`).
- Overloads: give the argument types (`new[] { typeof(int), typeof(bool) }`) or use `[HarmonyPatch(typeof(T), nameof(T.M), typeof(int))]`.
- **Inlined methods can't be patched.** IL2CPP inlines small methods into their callers: the patch applies, nothing ever calls it. Example: `weaponInfo.CheckStructureImpact`; patch `StructureDestructionManager.Damage` instead. If a patch never fires, check with a log line whether it is called at all, then patch the caller.
- Every call to a patched method crosses from native into managed code. Patches on hot methods (per frame, per raycast) must be tiny: filter early, never allocate.
- Prefer prefix/postfix. **Transpilers are risky**: you patch generated wrapper IL, not the native code.
- Patches applied from a live-loaded probe stay active until the probe removes them. Patching `LayoutItem` / `AssetReferenceRenderable` methods or building recipes (`RecipeBuilder.BuildAndAdd`) live crashed the game: do those at mod load only.

### Harmony in hot-reloaded probes

Patches from an earlier probe assembly stay applied after you load a new one, and stale patches can make the IL compilation of new patches on the same method fail. Give every probe run a fresh Harmony id (e.g. `"probe." + DateTime.Now.Ticks`), remember the previous id, and call `Harmony.UnpatchID(oldId)` before patching again.

## Finding types at runtime

- `AccessTools.TypeByName(...)` crashed the game twice (`Internal CLR error 0x80131506` inside MonoMod `CompileMethodHook`). Find types through the loaded assemblies:

```csharp
var t = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "OtherMod").GetType("OtherMod.SomeType");
```

- `GameObject.Find` only finds active objects. `Resources.FindObjectsOfTypeAll<T>()` finds inactive objects and prefabs too, but costs ~145 ms ([08](08-performance.md)). Tell prefabs from scene instances with `!go.scene.IsValid()`.

## Other traps (all observed)

| Trap | What happens | Do this |
|---|---|---|
| `SonsSaveTools.Register` twice with the same name | throws | register once (idempotent `Setup()`) |
| `IOnInWorldUpdateReceiver` for background logic | stops while inventory, book or menus are open | `GlobalEvents.OnUpdate` |
| Registering items in `OnGameStart` | the item vanishes from the inventory on a cold start | `OnSdkInitialized` + `BeforeLoadSave` |
| `AfterSaveLoading` to clean up after a save | it is a prefix in 0.8.6, runs before the save is written | treat it as "before save" |
| `Object.Instantiate` of an active prefab with `Awake` side effects | `Awake` runs immediately with the original's values | instantiate under an inactive parent, set fields, then activate |
| Moving an object with a `DistanceActivationBase` while it is active | it keeps the old position | move it while inactive |
| `SetActive(false)` on a Bolt scene entity | detached for good, error spam, desync | `Renderer.forceRenderingOff`, disable colliders ([07](07-multiplayer.md)) |
| Raycast "first hit" | often a `VailBushPusher` or actor trigger | iterate all hits |
| Linear color space UI | alpha 0.97 looks transparent | alpha 1 |
| Calling methods of an inactive system (`CraftingSystem` with the mat closed, `OnInteractWithItem`) | NRE inside the game | do it by hand ([04](04-game-api-cookbook.md#crafting)) |
| Probe changes `LocalizationSettings.SelectedLocale` | the player's own game opens in that language | restore + `PlayerPrefs.Save()` |
| `PlaceStructureNode` from code | `InputState.StructureCrafting` stays on, player stuck | restore with `GetState`/`SetState` |
| Release build pdb path | your Windows user name inside the dll | `DebugType none` in Release ([02](02-project-setup.md#release-packaging)) |
| C# cast of a wrapper to a subtype, e.g. `(RectTransform)transform` | `InvalidCastException` | `GetComponent<RectTransform>()` or `.TryCast<T>()` |
| `wrapperA != wrapperB` to check "still the same object" | always true, so the code re-runs every time | compare `.Pointer` |
| `FindObjectsOfType` to find props | inactive objects are skipped | `Resources.FindObjectsOfTypeAll<Transform>()` once, filtered by `gameObject.scene` |

## Native crashes

A native crash leaves `Latest.log` cut off mid-line, sometimes with nothing in `ErrorLog.log`.

1. Look at the last lines of `Latest.log`, `ErrorLog.log` and `Player.log`.
2. Windows Event Viewer → Application, event 1000/1026: faulting module (`GameAssembly.dll`, `UnityPlayer.dll`, `coreclr.dll`) and offset.
3. If it happens minutes into a session and moves around, suspect a GC-freed reference ([injected classes](#injected-classes-classinjector)): force `Il2CppSystem.GC.Collect()` (and `System.GC.Collect()`) in a probe, then repeat the action. If that makes it crash at once, you found it.
4. Advanced: an offset in `GameAssembly.dll` can be mapped to a method by building an RVA → method table at runtime (enumerate classes and methods with the `il2cpp_class_get_methods` export and record each method pointer minus the module base), then looking up the crash offset from the dump (`%LOCALAPPDATA%\CrashDumps`, if enabled).
5. `coreclr.dll` crashes after many live reloads in one session are the live bridge, not your mod ([09](09-testing.md#the-live-bridge)).
