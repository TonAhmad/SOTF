# 07. Multiplayer

Sons of the Forest uses **Photon Bolt** (`bolt.dll`, `bolt.user.dll`, `Bolt.Unity.dll`, `udpkit.dll`). A mod that only works in single player is half a mod: players expect co-op, and a client that lacks a feature, or gets kicked because of your mod, is a bug report.

## Roles

| State | `BoltNetwork.isRunning` | `isServer` | `isClient` |
|---|---|---|---|
| Single player | false | false | false |
| Host (listen server) | true | true | false |
| Dedicated server | true | true | false (`LoaderEnvironment.IsDedicatedServer` true, no local player) |
| Client | true | false | true |

- "Authority" checks should be `!BoltNetwork.isClient` (true for SP, host and dedicated server), not `isServer`.
- Players: `PlayerTracker.Instance.AllPlayers` (each has a `BoltEntity`). A dedicated server has no local player: guard every `LocalPlayer` access.
- In single player objects with a `BoltEntity` behave like normal objects and `Object.Instantiate` gives a working clone.
- Console commands only work in multiplayer with cheats on.

## Design: host-authoritative

1. **The host owns the state** (positions, contents, timers, saved data). Clients never write world state directly.
2. **Clients send requests** to the host (`GlobalTargets.OnlyServer`). The host validates them, applies them, and broadcasts the result.
3. **Every player runs the visuals locally** from the state it receives: models, particles, sounds, UI.
4. **Events are idempotent** (sending the full state of one object, not "+1"), so a lost or repeated message can't corrupt anything.
5. **Late joiners ask**: a client sends a "hello" in `OnGameStart` and the host answers with the full state. The host also broadcasts when something changes. **Never broadcast on a timer** (for example every second): a client that is still loading loses them and Bolt throws an NRE in `EventChannel.Lost`.
6. Every player needs the mod. Say so in the README and the listing, and degrade gracefully (no exceptions) if a peer lacks it.

Item exchanges (a client gives items to a host-owned object): the client removes the items first and sends the request; the host answers with what it could not use and the client adds those back. When the host itself is the one asking (`from == null` in `Read`), refund locally instead of sending.

## Custom packets: `SonsSdk.Networking.Packets`

```csharp
public class Net : Packets.NetEvent
{
    public static readonly Net Event = new();
    public override string Id => "MyMod_Net";

    public void Ask()
    {
        var p = NewPacket(1, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(0);
        Send(p);
    }

    public override void Read(UdpPacket packet, BoltConnection from) { var kind = packet.ReadByte(); }
}

Packets.Register(Net.Event);
```

A complete example with hello / state / request is in [`templates/Net.cs`](../templates/Net.cs). Facts from the SDK source (0.8.6):

- `Id` is hashed (`GetIdHash()`). Use a unique, prefixed id. `Register` throws if the id is already registered, so register once (idempotent `Setup()`).
- `NewPacket(size, ...)`: `size` is the number of payload bytes you will write. The SDK adds its header. Write with `WriteByte/WriteBool/WriteInt/WriteUInt/WriteLong/WriteFloat...` (`UdpKit.UdpPacket`) and read in the same order. Prefer fixed-size fields; if you send strings, size the packet generously (the string encoding size was not measured).
- Routing:
  - A **client** always sends to the host. The host calls `Read` for `Everyone`, `Others` and `OnlyServer`, then relays the packet: `Everyone` and `AllClients` to every client (including the sender), `Others` to every client except the sender.
  - The **host** sends `Everyone` / `Others` / `AllClients` to every client. **It does not call its own `Read`**: apply the change locally yourself.
  - `NewPacket(size, BoltConnection | uint connectionId)` targets one connection. Use it from the host. *(From a client, the 0.8.6 relay code does not appear to forward these; read from source, not tested.)*
  - In single player `Send` does nothing. Handle the SP path directly (`if (!BoltNetwork.isClient) Apply(...)`).
- `from` in `Read` is the sender's `BoltConnection` on the host, and `null` when the host is the source.
- Map a connection to a player by comparing `entity.source?.ConnectionId` / `entity.controller?.ConnectionId` of each player's `BoltEntity` (see `PlayerOf` in the template).
- `Packets.OnChatReceived` (host side, `Func<ChatEvent, bool>`): return true to swallow a chat message, e.g. for chat commands.
- `TryRelay<T>(packet, from)` reads a `BoltEntity` from the packet and forwards to a component implementing `Packets.IPacketReader`.

## Deterministic visuals

For effects made of many parts (sprays, throws, debris), never stream per-particle or per-frame data. Send **one small event** with the inputs (origin, aim direction, count, a random seed) and let every peer simulate the same visuals with `new System.Random(seed)`. Only the owner (the host for world state, the acting player for their own feedback) applies gameplay effects such as damage, items or state changes. Validate remote input on the host with sanity bounds (count limits, maximum distance from the sender's player, finite numbers) before applying anything.

## Game events

Vanilla Bolt events can be sent from mods. Example, a client adding ingredients to a blueprint node (what the game does when a player builds):

```csharp
var ev = StructureCraftingNodeAddIngredient.Create(GlobalTargets.OnlyServer);
ev.Target = nodeEntity; ev.IngredientId = 392; ev.Amount = 1; ev.Send();
var done = StructureCraftingNodeComplete.Create(GlobalTargets.OnlyServer);
done.Target = nodeEntity; done.Send();
```

(`TryAddIngredient` called on a client does not send the last ingredient.) Event and state GUIDs are in `SonsSdk.Networking.BoltFactories`.

## Networked objects (Bolt entities)

### What replicates by itself

- Vanilla structures, blueprint nodes and pickups placed through the game's own systems (`StructureCraftingSystem.PlaceStructureNode` on the host, `GardenPlot.TryAddItem` from a client, `PickUp.Collect`).
- `ImpactEffectManager.SpawnSurfaceImpactObject(..., networkRep: true)`.
- Many vanilla calls do **not**: a host calling `GardenPlot.PlantSeed()` directly is local only. Test every call you rely on with a real client.

### Custom Bolt prefabs

A new networked object needs a prefab with a `BoltEntity` and a unique prefab id, registered on **every** peer:

```csharp
static void Network(GameObject prefab, int id, string serializer = null)
{
    var entity = prefab.GetComponent<BoltEntity>() ?? prefab.AddComponent<BoltEntity>();
    entity._prefabId = id;
    entity._sceneGuid = string.Empty;
    if (serializer != null)
    {
        entity._serializerGuid = serializer;
        entity._queryOptionIEntityBehaviour = QueryOptions.GetComponentsInChildren;
    }
    EntityManager.RegisterPrefab(entity);
}
```

- `serializer` is a state GUID from `BoltFactories` (`BoltFactories.<State>`) when you reuse a vanilla state (a cloned device keeps the vanilla behaviour's network code).
- Spawn on the host: `BoltNetwork.isRunning ? BoltNetwork.Instantiate(prefab, pos, rot).gameObject : Object.Instantiate(prefab, pos, rot)`. Remove with `BoltNetwork.Destroy(go)` when the entity is attached, otherwise `Object.Destroy`.
- Pick ids far from vanilla and other mods. `CustomBlueprintManager` takes `recipeId - 1` (node) and `recipeId` (built structure) for itself.
- Don't nest a `BoltEntity` under another entity: `EntityBehaviour.entity` searches parents, and destroying an attached child logs errors.
- A cloned **pickup** also needs its own registered id: the pickup prefab has a `BoltEntity` (`CoopDynamicPickUp`), and when a client drops it the game sends a `DropItem` with that `PrefabId`.

### Clients receive entities while loading

A joining client gets structures, nodes and pickups **during loading, before `OnGameActivated`** and before bunker scenes exist. If your prefab id is not registered yet Bolt logs `Could not find game object for [PrefabId:N]`, then `exception thrown while unpacking data ... disconnecting`: the client connects and is kicked immediately.

Fix: register from a prefix on `Bolt.PrefabDatabase.Find(PrefabId)` for your id range, and make registration independent of scene objects (on a client, find the game's own network prefabs with `Resources.FindObjectsOfTypeAll<T>()` filtered by `!go.scene.IsValid()` and a `BoltEntity`, or build from item data):

```csharp
[HarmonyPatch(typeof(PrefabDatabase), nameof(PrefabDatabase.Find))]
static class FindPatch
{
    static void Prefix(PrefabId id)
    {
        if (Registered || id.Value < FirstId || id.Value > LastId) return;
        try { RegisterPrefabs(); } catch (Exception e) { RLog.Error(e); }
    }
}
```

Custom blueprint recipes must also exist before structures deserialize: prefix the `ScrewStructureManager` deserialize method ([04](04-game-api-cookbook.md#custom-blueprint-structures)).

### Scene entities

- Many bunker devices are scene `BoltEntity`s with `_detachOnDisable = true`. **Never `SetActive(false)` (or toggle) a Bolt scene entity**, not even to clone it: it detaches for good, spams errors and desyncs or disconnects players. To hide one use `Renderer.forceRenderingOff` and disable its colliders, canvases and lights. To clone one, `Object.Instantiate(go, inactiveParent)`.
- On a client the scene copies are destroyed and replaced by network copies as they attach. Several copies can share the same `SerializedName`. Don't keep references to scene instances across that point, don't sync by index or name; identify by position.
- Some devices behave differently per role in `Start` (host attaches, client destroys its local copy). Learn the per-role flow with a probe before cloning one.

### `DontDestroyOnLoad`

`BoltNetwork.Instantiate` creates the entity in the active scene and then Bolt moves it to `DontDestroyOnLoad`. In multiplayer every built structure and blueprint node lives there. "In DDOL means it's a prefab" is wrong: skip a DDOL object only if it has no attached entity:

```csharp
bool IsPrefab(GameObject root) => root.scene.name == "DontDestroyOnLoad" && !(root.GetComponent<BoltEntity>() is { } e && e.isAttached);
```

## Timing differences you will hit

- `PlaceStructureNode` on the host in multiplayer: the node appears a few frames later. Wait before looking for it.
- Hooks that run once in SP can run twice in MP (e.g. `GardenPlot.Awake` **and** `Attached` in the same frame). Guard work by instance id.
- Bolt calls `Attached()` on entity behaviours when the entity attaches to the network, after `Awake`. Hook both only if you guard against double work.
- Host-only systems (growth timers, storage) sync on their own schedule (garden growth every 5 s); don't fight them from the client.

- A player's Bolt id (`BoltEntity.networkId.PackedValue`) is the same on every peer, but **only for this session**. After a reload it points to nobody or to another player. Keep it in memory, never in `ICustomSaveable` data. World positions and world-sim `UniqueId`s are safe to save.
- Clients see an actor the host drives as a plain Bolt entity. Find yours by its net id as soon as it exists (in `LateUpdate`) and hide or dress it at once, or clients see the vanilla body for a frame.
- Bolt stops syncing far entities to a client. A test client must stand near the host's action.

## Saves in multiplayer

- The host's save contains the world (`ICustomSaveable` data included).
- **A coop client has its own save** (`Sons.Multiplayer.CoopSaveUtils.SavePlayerData()` / `LoadPlayerData()`, `SaveGameType.MultiplayerClient = 2`). It serializes **every** `ICustomSaveable`, even with `IncludeInPlayerSave => false`, and loads them on join, when `BoltNetwork.isClient` is already true. Host-owned world data must **skip `Load` on clients**, or the client spawns stale duplicates:

```csharp
public void Load(Data d) { if (BoltNetwork.isClient) return; Apply(d); }
```

## Remote players' hands

Other players see your custom held item only if their copy of your avatar has the item's prop: prefix `Sons.Multiplayer.Client.CoopPlayerRemoteSetup.AddHeldItem` and add the `InventoryProps.PropDefinition` to that remote avatar's `_inventoryProps` ([04](04-game-api-cookbook.md#held-item)).

## Dedicated servers

- `manifest.json` `"platform": "Universal"` (or `Server`), otherwise the server doesn't load the mod. Dependencies go in the server's `Libs/`.
- `OnSdkInitialized` is **not** called on a dedicated server (no title scene). Put registration (packets, saveables, update hooks) in an idempotent `Setup()` that is also called from `IOnBeforeLoadSaveReceiver.OnBeforeLoadSave` and `OnGameStart`.
- Guard every `LocalPlayer` access with `!LoaderEnvironment.IsDedicatedServer`.
- Server logs: `<ServerDir>/_RedLoader/Latest.log` for `RLog`; game exceptions go to the server's stdout.
- RedLoader 0.8+ does not run on Linux Docker servers (issue #44).
- Joining a server from a test client by IP: `CoopSteamManager.ShowDedicatedServerJoinByIpDialog("<LAN IP>:<game port>")` then `ModalDialogManager._instance.Current.OnOption1()`. Loopback or the query port fail with NotFound.

## Testing multiplayer

See [09-testing](09-testing.md#multiplayer-tests). The minimum before publishing: host + one client, both joining a save that already contains your objects, plus building/using the feature from the client.
