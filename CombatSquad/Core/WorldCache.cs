using System.Collections;
using Construction;
using RedLoader;
using Sons.Crafting.Structures;
using Sons.Gameplay.Cooking;
using Sons.Inventory;
using TheForest.World;
using UnityEngine;

namespace CombatSquad.Core;

public static class WorldCache
{
    private const float DoorRefreshInterval = 15f;

    public static readonly List<StructureCraftingNode> BlueprintNodes = new();
    public static readonly List<StructureStorage> Storages = new();
    public static readonly List<DryingRackScrewStructure> DryingRacks = new();
    public static readonly List<CookingSurface> CookingSurfaces = new();
    public static readonly List<ScrewStructureDestruction> Destructibles = new();
    public static readonly List<DefensiveWallGateControl> WallGates = new();
    public static readonly List<DoorStructure> DoorStructures = new();
    public static readonly List<AutomatedDoorSystem> AutomatedDoors = new();
    public static readonly List<DoorGeneric> GenericDoors = new();

    private static readonly HashSet<int> BlueprintIds = new();
    private static readonly HashSet<int> StorageIds = new();
    private static readonly HashSet<int> RackIds = new();
    private static readonly HashSet<int> CookingIds = new();
    private static readonly HashSet<int> DestructibleIds = new();
    private static readonly HashSet<int> WallGateIds = new();
    private static readonly HashSet<int> DoorStructureIds = new();
    private static readonly HashSet<int> AutomatedDoorIds = new();
    private static readonly HashSet<int> GenericDoorIds = new();

    private static bool _initialScanScheduled;
    private static float _nextDoorRefreshTime;

    public static void Reset()
    {
        BlueprintNodes.Clear();
        Storages.Clear();
        DryingRacks.Clear();
        CookingSurfaces.Clear();
        Destructibles.Clear();
        WallGates.Clear();
        DoorStructures.Clear();
        AutomatedDoors.Clear();
        GenericDoors.Clear();

        BlueprintIds.Clear();
        StorageIds.Clear();
        RackIds.Clear();
        CookingIds.Clear();
        DestructibleIds.Clear();
        WallGateIds.Clear();
        DoorStructureIds.Clear();
        AutomatedDoorIds.Clear();
        GenericDoorIds.Clear();

        _initialScanScheduled = false;
        _nextDoorRefreshTime = 0f;
    }

    public static void ScheduleInitialScan()
    {
        if (_initialScanScheduled) return;
        _initialScanScheduled = true;
        InitialScanRoutine().RunCoro();
    }

    private static IEnumerator InitialScanRoutine()
    {
        yield return new WaitForSeconds(2.0f);
        try
        {
            var nodes = UnityEngine.Object.FindObjectsOfType<StructureCraftingNode>();
            if (nodes != null)
            {
                for (int i = 0; i < nodes.Length; i++) RegisterBlueprint(nodes[i]);
            }

            var storages = UnityEngine.Object.FindObjectsOfType<StructureStorage>();
            if (storages != null)
            {
                for (int i = 0; i < storages.Length; i++) RegisterStorage(storages[i]);
            }

            var racks = UnityEngine.Object.FindObjectsOfType<DryingRackScrewStructure>();
            if (racks != null)
            {
                for (int i = 0; i < racks.Length; i++) RegisterDryingRack(racks[i]);
            }

            var cookers = UnityEngine.Object.FindObjectsOfType<CookingSurface>();
            if (cookers != null)
            {
                for (int i = 0; i < cookers.Length; i++) RegisterCookingSurface(cookers[i]);
            }

            var destructibles = UnityEngine.Object.FindObjectsOfType<ScrewStructureDestruction>();
            if (destructibles != null)
            {
                for (int i = 0; i < destructibles.Length; i++) RegisterDestructible(destructibles[i]);
            }

            ScanAllDoors();
            _nextDoorRefreshTime = Time.time + DoorRefreshInterval;

            RLog.Msg($"[CombatSquad] WorldCache scan: blueprints={BlueprintNodes.Count}, storages={Storages.Count}, racks={DryingRacks.Count}, cookers={CookingSurfaces.Count}, doors={DoorStructures.Count + WallGates.Count + AutomatedDoors.Count + GenericDoors.Count}");
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] WorldCache initial scan error: " + e.Message);
        }
    }

    public static void RefreshDoorsIfNeeded()
    {
        if (!_initialScanScheduled || Time.time < _nextDoorRefreshTime) return;
        _nextDoorRefreshTime = Time.time + DoorRefreshInterval;
        try
        {
            ScanAllDoors();
        }
        catch
        {
        }
    }

    private static void ScanAllDoors()
    {
        var gates = UnityEngine.Object.FindObjectsOfType<DefensiveWallGateControl>();
        if (gates != null)
        {
            for (int i = 0; i < gates.Length; i++) RegisterWallGate(gates[i]);
        }

        var doors = UnityEngine.Object.FindObjectsOfType<DoorStructure>();
        if (doors != null)
        {
            for (int i = 0; i < doors.Length; i++) RegisterDoorStructure(doors[i]);
        }

        var autoDoors = UnityEngine.Object.FindObjectsOfType<AutomatedDoorSystem>();
        if (autoDoors != null)
        {
            for (int i = 0; i < autoDoors.Length; i++) RegisterAutomatedDoor(autoDoors[i]);
        }

        var genericDoors = UnityEngine.Object.FindObjectsOfType<DoorGeneric>();
        if (genericDoors != null)
        {
            for (int i = 0; i < genericDoors.Length; i++) RegisterGenericDoor(genericDoors[i]);
        }
    }

    public static void RegisterBlueprint(StructureCraftingNode node)
    {
        if (node == null || IsTemplatePrefab(node.gameObject)) return;
        if (BlueprintIds.Add(node.GetInstanceID())) BlueprintNodes.Add(node);
    }

    public static void RegisterStorage(StructureStorage storage)
    {
        if (storage == null || IsTemplatePrefab(storage.gameObject)) return;
        if (StorageIds.Add(storage.GetInstanceID())) Storages.Add(storage);
    }

    public static void RegisterDryingRack(DryingRackScrewStructure rack)
    {
        if (rack == null || IsTemplatePrefab(rack.gameObject)) return;
        if (RackIds.Add(rack.GetInstanceID())) DryingRacks.Add(rack);
    }

    public static void RegisterCookingSurface(CookingSurface surface)
    {
        if (surface == null || IsTemplatePrefab(surface.gameObject)) return;
        if (CookingIds.Add(surface.GetInstanceID())) CookingSurfaces.Add(surface);
    }

    public static void RegisterDestructible(ScrewStructureDestruction dest)
    {
        if (dest == null || IsTemplatePrefab(dest.gameObject)) return;
        if (dest.gameObject.name.Contains("CraftingNode")) return;
        if (DestructibleIds.Add(dest.GetInstanceID())) Destructibles.Add(dest);
    }

    public static void RegisterWallGate(DefensiveWallGateControl gate)
    {
        if (gate == null || IsTemplatePrefab(gate.gameObject)) return;
        if (WallGateIds.Add(gate.GetInstanceID())) WallGates.Add(gate);
    }

    public static void RegisterWallGateFromStructure(DefensiveWallGateStructure structure)
    {
        if (structure == null || IsTemplatePrefab(structure.gameObject)) return;
        var inChildren = structure.GetComponentsInChildren<DefensiveWallGateControl>(true);
        if (inChildren != null)
        {
            for (int i = 0; i < inChildren.Length; i++) RegisterWallGate(inChildren[i]);
        }
        var inParent = structure.GetComponentInParent<DefensiveWallGateControl>();
        if (inParent != null) RegisterWallGate(inParent);
    }

    public static void RegisterDoorStructure(DoorStructure door)
    {
        if (door == null || IsTemplatePrefab(door.gameObject)) return;
        if (DoorStructureIds.Add(door.GetInstanceID())) DoorStructures.Add(door);
    }

    public static void RegisterAutomatedDoor(AutomatedDoorSystem door)
    {
        if (door == null || IsTemplatePrefab(door.gameObject)) return;
        if (AutomatedDoorIds.Add(door.GetInstanceID())) AutomatedDoors.Add(door);
    }

    public static void RegisterGenericDoor(DoorGeneric door)
    {
        if (door == null || IsTemplatePrefab(door.gameObject)) return;
        if (GenericDoorIds.Add(door.GetInstanceID())) GenericDoors.Add(door);
    }

    public static StructureCraftingNode FindNearestBlueprint(Vector3 pos, float maxDist)
    {
        float bestSqr = maxDist * maxDist;
        StructureCraftingNode best = null;
        for (int i = BlueprintNodes.Count - 1; i >= 0; i--)
        {
            var n = BlueprintNodes[i];
            if (n == null || !n.gameObject.activeInHierarchy || n.IsStructureComplete())
            {
                if (n == null) BlueprintNodes.RemoveAt(i);
                continue;
            }
            float d = (n.transform.position - pos).sqrMagnitude;
            if (d < bestSqr)
            {
                bestSqr = d;
                best = n;
            }
        }
        return best;
    }

    public static ScrewStructureDestruction FindNearestDamagedStructure(Vector3 pos, float maxDist)
    {
        float bestSqr = maxDist * maxDist;
        ScrewStructureDestruction best = null;
        for (int i = Destructibles.Count - 1; i >= 0; i--)
        {
            var s = Destructibles[i];
            if (s == null)
            {
                Destructibles.RemoveAt(i);
                continue;
            }
            if (!s.gameObject.activeInHierarchy || s._structureHp <= 0 || s._currentHp >= s._structureHp) continue;
            float d = (s.transform.position - pos).sqrMagnitude;
            if (d < bestSqr)
            {
                bestSqr = d;
                best = s;
            }
        }
        return best;
    }

    public static DryingRackScrewStructure FindNearestDryingRack(Vector3 pos, float maxDist, bool requireOpenHook)
    {
        float bestSqr = maxDist * maxDist;
        DryingRackScrewStructure best = null;
        for (int i = DryingRacks.Count - 1; i >= 0; i--)
        {
            var r = DryingRacks[i];
            if (r == null)
            {
                DryingRacks.RemoveAt(i);
                continue;
            }
            if (!r.gameObject.activeInHierarchy) continue;
            if (requireOpenHook && !r.HasAvailableHooks()) continue;
            float d = (r.transform.position - pos).sqrMagnitude;
            if (d < bestSqr)
            {
                bestSqr = d;
                best = r;
            }
        }
        return best;
    }

    public static CookingSurface FindNearestCookingSurface(Vector3 pos, float maxDist)
    {
        float bestSqr = maxDist * maxDist;
        CookingSurface best = null;
        for (int i = CookingSurfaces.Count - 1; i >= 0; i--)
        {
            var c = CookingSurfaces[i];
            if (c == null)
            {
                CookingSurfaces.RemoveAt(i);
                continue;
            }
            if (!c.gameObject.activeInHierarchy) continue;
            float d = (c.transform.position - pos).sqrMagnitude;
            if (d < bestSqr)
            {
                bestSqr = d;
                best = c;
            }
        }
        return best;
    }

    public static StructureStorage FindNearestStorage(Vector3 pos, float maxDist)
    {
        float bestSqr = maxDist * maxDist;
        StructureStorage best = null;
        for (int i = Storages.Count - 1; i >= 0; i--)
        {
            var s = Storages[i];
            if (s == null)
            {
                Storages.RemoveAt(i);
                continue;
            }
            if (!s.gameObject.activeInHierarchy || s._itemInstanceManager == null) continue;
            float d = (s.transform.position - pos).sqrMagnitude;
            if (d < bestSqr)
            {
                bestSqr = d;
                best = s;
            }
        }
        return best;
    }

    private static bool IsTemplatePrefab(GameObject go)
    {
        if (go == null || !go.scene.IsValid()) return true;
        if (go.scene.name == "DontDestroyOnLoad")
        {
            var e = go.GetComponent<BoltEntity>();
            return e == null || !e.isAttached;
        }
        return false;
    }
}
