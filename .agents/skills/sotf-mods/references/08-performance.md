# 08. Performance

The game already runs close to the limit on many PCs. A mod that costs 1 ms per frame, or causes a 100 ms hitch once a second, gets noticed and uninstalled. Players describe periodic scans as "stutter like a clock".

## Measured costs (RedLoader 0.8.6, a normal save)

| Operation | Cost |
|---|---|
| Loaded objects in a typical world | ~2.3 million |
| `Resources.FindObjectsOfTypeAll<T>()` | ~145 ms per call |
| `Object.FindObjectsOfType<T>()` | ~135 ms per call |
| `Resources.FindObjectsOfTypeAll<Object>()` | creates wrappers for every object; memory commit jumps by many GB. Never |
| One Il2Cpp interop call (property get, method call) | ~1 µs |
| UI refresh of 231 items, naive vs cached | 9.15 ms → 0.79 ms |

## Rules

1. **No scans on a timer or per frame.** No `FindObjectsOfType`, `FindObjectsOfTypeAll`, `GetComponentsInChildren` over the world, `GameObject.Find` loops in `OnUpdate` or in a "every N seconds" check.
2. **Learn about objects through hooks.** A Harmony postfix on the object's `Start` / `Awake` / `Attached` / setup method adds the instance to your list and sets a dirty flag. Do **one** full scan when your feature activates (during loading) to pick up what already existed.
3. **Keep lists clean**: drop destroyed entries (`x == null`) when you iterate, key by `GetInstanceID()` ([05](05-il2cpp-gotchas.md#how-the-wrappers-behave)).
4. **Gate per-frame work cheaply.** Check `sqrMagnitude` to the player every 0.25 s; only when the player is near (or holding your tool) run raycasts, LINQ, `GetComponentsInChildren`, `ToArray()`.
5. **Reset once on state change**, not every frame (hide a prompt when leaving range, not "hide it every frame while out of range").
6. **Cache everything derived from game data** per id (`ItemData` lookups, icons, localized titles, materials). Every interop call costs.
7. **Don't repaint UI that didn't change.** Compare the new state with the last one per element. Moving elements go on their own nested `Canvas`.
8. **Allocate nothing in hot paths**: no LINQ, no closures, no string formatting per frame. Reuse lists and arrays (`Physics.RaycastNonAlloc`, `Physics.OverlapSphereNonAlloc`; both are in the interop, test them once since some physics queries are stripped natively).
9. **Network on change, not on a timer** ([07](07-multiplayer.md)).
10. **Budget expensive world effects.** A felled tree bursts into 100+ physics pieces: allow a couple, then one every few seconds. A custom furry model's hair cards were 86% of its triangles; halving them was invisible in game.
11. **Never `FindObjectsOfType<MeshRenderer>`** (or any renderer type) at runtime: it froze the game for 1-2 s.
12. **Prefer the game's callbacks over polling input**: if you must read input every frame, read the game's `InputAction` (`WasPressedThisFrame`), which is cheap, and return early when `!LocalPlayer.IsInWorld`.

## Pattern

```csharp
static readonly List<Thing> Things = new();
static bool _dirty = true;
static float _next;

[HarmonyPatch(typeof(Thing), nameof(Thing.Start))]
static class OnThingStart { static void Postfix(Thing __instance) { Things.Add(__instance); _dirty = true; } }

static void InitialScan() { foreach (var t in Object.FindObjectsOfType<Thing>()) Things.Add(t); }

static void OnUpdate()
{
    if (Time.time < _next) return;
    _next = Time.time + 0.25f;
    var p = LocalPlayer.Transform.position;
    for (var i = Things.Count - 1; i >= 0; i--)
    {
        var t = Things[i];
        if (t == null) { Things.RemoveAt(i); continue; }
        if ((t.transform.position - p).sqrMagnitude < 25f) Near(t);
    }
}
```

The template's `Tick` in [`templates/MyMod.cs`](../templates/MyMod.cs) follows the same idea.

## Measuring

- Wrap the suspect code in a `System.Diagnostics.Stopwatch` and log the average of many runs. In a live probe: `var sw = Stopwatch.StartNew(); for (...) Run(); Log(sw.Elapsed.TotalMilliseconds / n);`.
- Frame time: compare `Time.unscaledDeltaTime` (or your own `Time.realtimeSinceStartup` deltas) with your mod on and off, in the same spot, same view direction.
- A hitch once per second means a timer with a scan; a constant cost means per-frame work; a hitch on opening a menu means UI building.
- Memory: watch the process commit in Task Manager while repeating an action; a steady climb is a leak (objects or textures created and never destroyed).
- **Measure in a clean state.** Other heavy processes on the machine (builds, a second game copy, encoders) inflate frame times. Compare mod on vs off in the same session, same place, same view.
- Example: a pouring effect (particles + sound) cost 0.3–0.7 ms per frame while active. Creating its `ParticleSystem` the first time took ~15 ms, so it is created lazily on first use and cached, never per pour.

A game running in the background (a dev instance without focus) is capped at about 30 fps, so frame times measured there are not real. Measure with the game focused.

## Hot loops

- Rank candidates (nearest object, nearest target) by **squared distance**: `(a - b).sqrMagnitude` compared with `r * r`. No `Vector3.Distance`, no `Mathf.Sqrt`, no `OrderBy`/LINQ per frame.
- Keep the best candidate in locals while iterating instead of building and sorting a list.
- Cache `transform` positions you read many times per frame in a local.

## Startup

- Heavy work belongs in loading (`OnGameStart`, `BeforeLoadSave`), not in the first seconds of gameplay, and never in the constructor.
- Load textures, bundles and sounds once and keep them (`hideFlags = HideAndDontSave` on textures you keep).
