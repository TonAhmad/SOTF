using System.Collections;
using System.Text;
using Construction;
using RedLoader;
using Sons.Crafting.Structures;
using TheForest.Player.Actions;
using TheForest.Utils;
using TheForest.World;
using UnityEngine;

namespace CombatSquad.Core;

public static class WorldCache
{
    private const float DoorRefreshInterval = 15f;
    private const float BlueprintRefreshInterval = 5f;

    public static readonly List<StructureCraftingNode> BlueprintNodes = new();
    public static readonly List<ScrewStructureDestruction> Destructibles = new();
    public static readonly List<RampStructure> Ramps = new();
    public static readonly List<DefensiveWallGateControl> WallGates = new();
    public static readonly List<DoorStructure> DoorStructures = new();
    public static readonly List<AutomatedDoorSystem> AutomatedDoors = new();
    public static readonly List<DoorGeneric> GenericDoors = new();

    private static readonly HashSet<int> BlueprintIds = new();
    private static readonly HashSet<int> DestructibleIds = new();
    private static readonly HashSet<int> RampIds = new();
    private static readonly HashSet<int> WallGateIds = new();
    private static readonly HashSet<int> DoorStructureIds = new();
    private static readonly HashSet<int> AutomatedDoorIds = new();
    private static readonly HashSet<int> GenericDoorIds = new();
    private static readonly Dictionary<int, float> SkippedBlueprintsUntil = new();

    private static bool _initialScanScheduled;
    private static float _nextDoorRefreshTime;
    private static float _nextBlueprintRefreshTime;

    public static void Reset()
    {
        BlueprintNodes.Clear();
        Destructibles.Clear();
        Ramps.Clear();
        WallGates.Clear();
        DoorStructures.Clear();
        AutomatedDoors.Clear();
        GenericDoors.Clear();

        BlueprintIds.Clear();
        DestructibleIds.Clear();
        RampIds.Clear();
        WallGateIds.Clear();
        DoorStructureIds.Clear();
        AutomatedDoorIds.Clear();
        GenericDoorIds.Clear();
        SkippedBlueprintsUntil.Clear();

        _initialScanScheduled = false;
        _nextDoorRefreshTime = 0f;
        _nextBlueprintRefreshTime = 0f;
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
            RefreshBlueprintsNow();

            var destructibles = UnityEngine.Object.FindObjectsOfType<ScrewStructureDestruction>();
            if (destructibles != null)
            {
                for (int i = 0; i < destructibles.Length; i++) RegisterDestructible(destructibles[i]);
            }

            ScanAllDoorsAndRamps();
            _nextDoorRefreshTime = Time.time + DoorRefreshInterval;
            _nextBlueprintRefreshTime = Time.time + BlueprintRefreshInterval;

            RLog.Msg($"[CombatSquad] WorldCache scan: blueprints={BlueprintNodes.Count}, destructibles={Destructibles.Count}, ramps={Ramps.Count}, doors={DoorStructures.Count + WallGates.Count + AutomatedDoors.Count + GenericDoors.Count}");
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
            ScanAllDoorsAndRamps();
        }
        catch
        {
        }
    }

    public static void RefreshBlueprintsIfNeeded()
    {
        if (!_initialScanScheduled || Time.time < _nextBlueprintRefreshTime) return;
        _nextBlueprintRefreshTime = Time.time + BlueprintRefreshInterval;
        RefreshBlueprintsNow();
    }

    public static void RefreshBlueprintsNow()
    {
        SyncActiveBlueprintsFromSystem();
    }

    private static void SyncActiveBlueprintsFromSystem()
    {
        try
        {
            if (StructureCraftingSystem.TryGetInstance(out var sys) && sys != null && sys._activeStructureNodes != null)
            {
                var sysNodes = sys._activeStructureNodes;
                for (int i = 0; i < sysNodes.Count; i++) RegisterBlueprint(sysNodes[i], trustedLive: true);
                return;
            }

            var liveNodes = StructureCraftingNode.StructureNodes;
            if (liveNodes != null)
            {
                for (int i = 0; i < liveNodes.Count; i++) RegisterBlueprint(liveNodes[i], trustedLive: true);
            }
        }
        catch
        {
        }
    }

    private static void ScanAllDoorsAndRamps()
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

        var ramps = UnityEngine.Object.FindObjectsOfType<RampStructure>();
        if (ramps != null)
        {
            for (int i = 0; i < ramps.Length; i++) RegisterRamp(ramps[i]);
        }
    }

    private static bool IsUnplacedPreviewBlueprint(StructureCraftingNode node)
    {
        if (node == null) return true;
        try
        {
            var placeAction = LocalPlayer.Inventory?._playerStructurePlaceAction;
            if (placeAction == null) return false;

            if (placeAction._defaultPlaceOperation?.PreviewStructureNode is { } singlePreview &&
                singlePreview.Pointer == node.Pointer)
            {
                return true;
            }

            if (placeAction._treeStructurePlaceOperation?.PreviewStructureNode is { } treePreview &&
                treePreview.Pointer == node.Pointer)
            {
                return true;
            }

            var batches = placeAction._multiplePlaceOperation?._nodesBetweenPoints;
            if (batches != null)
            {
                for (int i = 0; i < batches.Count; i++)
                {
                    var row = batches[i];
                    if (row == null) continue;
                    for (int j = 0; j < row.Count; j++)
                    {
                        var elem = row[j];
                        if (elem != null && elem.Pointer == node.Pointer) return true;
                    }
                }
            }

            if (placeAction.InPlacementMode && !IsInActiveStructureNodes(node.Pointer))
            {
                return true;
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool IsInActiveStructureNodes(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return false;
        try
        {
            if (StructureCraftingSystem.TryGetInstance(out var sys) && sys != null && sys._activeStructureNodes != null)
            {
                var sysNodes = sys._activeStructureNodes;
                for (int i = 0; i < sysNodes.Count; i++)
                {
                    var n = sysNodes[i];
                    if (n != null && n.Pointer == ptr) return true;
                }
                return false;
            }
        }
        catch
        {
        }
        return true;
    }

    public static bool IsPlacedActiveBlueprint(StructureCraftingNode node)
    {
        if (node == null || node.gameObject == null || !node.gameObject.activeInHierarchy) return false;
        try
        {
            if (node._pendingDestroy) return false;
        }
        catch
        {
            return false;
        }

        if (IsUnplacedPreviewBlueprint(node)) return false;

        return IsInActiveStructureNodes(node.Pointer);
    }

    public static void RegisterBlueprint(StructureCraftingNode node, bool trustedLive = false)
    {
        if (node == null || node.gameObject == null || !node.gameObject.scene.IsValid()) return;
        try
        {
            if (node._pendingDestroy) return;
        }
        catch
        {
            return;
        }
        if (IsUnplacedPreviewBlueprint(node)) return;
        if (!trustedLive && IsTemplatePrefab(node.gameObject)) return;
        if (BlueprintIds.Add(node.GetInstanceID())) BlueprintNodes.Add(node);
    }

    public static void TemporarilySkipBlueprint(int instanceId, float seconds = 12f)
    {
        SkippedBlueprintsUntil[instanceId] = Time.time + seconds;
    }

    private static bool IsBlueprintTemporarilySkipped(int instanceId)
    {
        if (!SkippedBlueprintsUntil.TryGetValue(instanceId, out float until)) return false;
        if (Time.time >= until)
        {
            SkippedBlueprintsUntil.Remove(instanceId);
            return false;
        }
        return true;
    }

    public static void RegisterDestructible(ScrewStructureDestruction dest)
    {
        if (dest == null || IsTemplatePrefab(dest.gameObject)) return;
        if (dest.gameObject.name.Contains("CraftingNode")) return;
        if (DestructibleIds.Add(dest.GetInstanceID())) Destructibles.Add(dest);
    }

    public static void RegisterRamp(RampStructure ramp)
    {
        if (ramp == null || IsTemplatePrefab(ramp.gameObject)) return;
        if (RampIds.Add(ramp.GetInstanceID())) Ramps.Add(ramp);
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

    public static bool IsBlueprintCompleteSafe(StructureCraftingNode node)
    {
        if (node == null) return true;
        try
        {
            return node.IsStructureComplete();
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetValidatedLinkPos(StructureCraftingNode.CraftingIngredientLink link, Vector3 nodePos, out Vector3 pos)
    {
        pos = nodePos;
        if (link == null) return false;
        try
        {
            var nextTr = link.NextAddTransform();
            if (nextTr != null && Vector3.SqrMagnitude(nextTr.position - nodePos) <= 225f)
            {
                pos = nextTr.position;
                return true;
            }
        }
        catch
        {
        }
        return false;
    }

    private static int GetLinkRemainingSafe(StructureCraftingNode.CraftingIngredientLink link)
    {
        if (link == null) return 0;
        try
        {
            return link.RemainingCount;
        }
        catch
        {
            try
            {
                return System.Math.Max(0, link.TotalCount - link.AppliedCount);
            }
            catch
            {
                return 0;
            }
        }
    }

    public static bool TryGetNextBlueprintIngredient(StructureCraftingNode node, out int itemId, out Vector3 targetPos)
    {
        itemId = 0;
        targetPos = Vector3.zero;
        if (!IsPlacedActiveBlueprint(node) || IsBlueprintCompleteSafe(node))
        {
            return false;
        }

        Vector3 nodePos = node.transform.position;
        targetPos = nodePos;

        // Priority 1: Native ordered required ingredient
        try
        {
            int reqId = node.GetNextRequiredIngredientId();
            if (reqId > 0)
            {
                itemId = reqId;
                if (node.TryGetCraftingIngredientLink(reqId, out var reqLink) &&
                    TryGetValidatedLinkPos(reqLink, nodePos, out Vector3 reqPos))
                {
                    targetPos = reqPos;
                }
                return true;
            }
        }
        catch
        {
        }

        // Priority 2: IVailCraftingNode fallback
        try
        {
            if (node.Sons_Ai_Vail_IVailCraftingNode_GetNextItem(out int vailId, out int _) && vailId > 0)
            {
                itemId = vailId;
                return true;
            }
        }
        catch
        {
        }

        // Priority 3: Direct link list scan (isolated per-link try/catch)
        try
        {
            var links = node._craftingIngredientLinks;
            if (links != null)
            {
                for (int i = 0; i < links.Count; i++)
                {
                    try
                    {
                        var link = links[i];
                        if (GetLinkRemainingSafe(link) <= 0 || link.Ingredient == null) continue;
                        int id = link.Ingredient.ItemId;
                        if (id <= 0) continue;

                        itemId = id;
                        if (TryGetValidatedLinkPos(link, nodePos, out Vector3 linkPos))
                        {
                            targetPos = linkPos;
                        }
                        return true;
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }

        // Priority 4: Raw needed IDs list
        try
        {
            var needed = new Il2CppSystem.Collections.Generic.List<int>();
            node.GetNeededIngredientIds(ref needed);
            if (needed != null && needed.Count > 0 && needed[0] > 0)
            {
                itemId = needed[0];
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private static bool TryAddSingleId(StructureCraftingNode node, int id)
    {
        if (node == null || id <= 0) return false;
        try
        {
            if (node.TryAddIngredient(id, 1, false)) return true;
        }
        catch
        {
        }

        try
        {
            if (node.Sons_Ai_Vail_IVailCraftingNode_TryAddItem(id, 1)) return true;
        }
        catch
        {
        }

        return false;
    }

    public static bool TryContributeToBlueprint(StructureCraftingNode node, int preferredId, out int addedId)
    {
        addedId = 0;
        if (!IsPlacedActiveBlueprint(node) || IsBlueprintCompleteSafe(node))
        {
            return false;
        }

        int reqId = 0;
        try
        {
            reqId = node.GetNextRequiredIngredientId();
            if (TryAddSingleId(node, reqId))
            {
                addedId = reqId;
                return true;
            }
        }
        catch
        {
        }

        if (preferredId > 0 && preferredId != reqId && TryAddSingleId(node, preferredId))
        {
            addedId = preferredId;
            return true;
        }

        try
        {
            if (node.Sons_Ai_Vail_IVailCraftingNode_GetNextItem(out int vailId, out int _) &&
                TryAddSingleId(node, vailId))
            {
                addedId = vailId;
                return true;
            }
        }
        catch
        {
        }

        try
        {
            var links = node._craftingIngredientLinks;
            if (links != null)
            {
                for (int i = 0; i < links.Count; i++)
                {
                    try
                    {
                        var link = links[i];
                        if (GetLinkRemainingSafe(link) <= 0 || link.Ingredient == null) continue;
                        int linkId = link.Ingredient.ItemId;
                        if (linkId <= 0) continue;

                        if (TryAddSingleId(node, linkId))
                        {
                            addedId = linkId;
                            return true;
                        }

                        if (link.TryAddIngredient(linkId))
                        {
                            try { node.RefreshIngredientUI(); } catch { }
                            addedId = linkId;
                            return true;
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }

        try
        {
            var needed = new Il2CppSystem.Collections.Generic.List<int>();
            node.GetNeededIngredientIds(ref needed);
            if (needed != null)
            {
                for (int i = 0; i < needed.Count; i++)
                {
                    int id = needed[i];
                    if (TryAddSingleId(node, id))
                    {
                        addedId = id;
                        return true;
                    }
                }
            }
        }
        catch
        {
        }

        return false;
    }

    public static StructureCraftingNode FindNearestBlueprint(Vector3 baseOrigin, Vector3 builderPos, float maxFlatRadius)
    {
        float maxRadiusSqr = maxFlatRadius * maxFlatRadius;
        float bestBuilderSqr = float.MaxValue;
        StructureCraftingNode best = null;

        SyncActiveBlueprintsFromSystem();

        for (int i = BlueprintNodes.Count - 1; i >= 0; i--)
        {
            var n = BlueprintNodes[i];
            if (n == null)
            {
                BlueprintNodes.RemoveAt(i);
                continue;
            }

            if (!IsPlacedActiveBlueprint(n)) continue;
            int instId = n.GetInstanceID();
            if (IsBlueprintTemporarilySkipped(instId)) continue;
            if (!TryGetNextBlueprintIngredient(n, out _, out Vector3 piecePos)) continue;

            Vector3 nodePos = n.transform.position;
            if (FlatDistSqr(nodePos, baseOrigin) > maxRadiusSqr &&
                FlatDistSqr(piecePos, baseOrigin) > maxRadiusSqr)
            {
                continue;
            }

            float dBuilder = FlatDistSqr(piecePos, builderPos);
            if (dBuilder < bestBuilderSqr)
            {
                bestBuilderSqr = dBuilder;
                best = n;
            }
        }

        return best;
    }

    public static ScrewStructureDestruction FindNearestDamagedStructure(Vector3 baseOrigin, Vector3 builderPos, float maxFlatRadius)
    {
        float maxRadiusSqr = maxFlatRadius * maxFlatRadius;
        float bestBuilderSqr = float.MaxValue;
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

            Vector3 p = s.transform.position;
            if (FlatDistSqr(p, baseOrigin) > maxRadiusSqr) continue;

            float dBuilder = FlatDistSqr(p, builderPos);
            if (dBuilder < bestBuilderSqr)
            {
                bestBuilderSqr = dBuilder;
                best = s;
            }
        }

        return best;
    }

    public static RampStructure FindConnectingRamp(Vector3 actorPos, Vector3 destination, float maxSearchRadius = 30f)
    {
        float maxSqr = maxSearchRadius * maxSearchRadius;
        float bestScore = float.MaxValue;
        RampStructure best = null;
        bool goingUp = destination.y > actorPos.y;

        for (int i = Ramps.Count - 1; i >= 0; i--)
        {
            var r = Ramps[i];
            if (r == null)
            {
                Ramps.RemoveAt(i);
                continue;
            }
            if (!r.gameObject.activeInHierarchy) continue;

            try
            {
                r.CalcRampPositions(out Vector3 highPos, out Vector3 lowPos, out _);
                if (lowPos.y > highPos.y)
                {
                    (highPos, lowPos) = (lowPos, highPos);
                }

                if (highPos.y - lowPos.y < 0.8f || Vector3.SqrMagnitude(highPos - lowPos) < 0.25f) continue;

                Vector3 entryPos = goingUp ? lowPos : highPos;
                Vector3 exitPos = goingUp ? highPos : lowPos;

                // Ensure entry end is near our current floor and exit end moves us toward destination floor
                if (Mathf.Abs(entryPos.y - actorPos.y) > 2.8f) continue;
                if (goingUp && exitPos.y <= actorPos.y + 0.8f) continue;
                if (!goingUp && exitPos.y >= actorPos.y - 0.8f) continue;

                float entryDistSqr = FlatDistSqr(entryPos, actorPos);
                if (entryDistSqr > maxSqr) continue;

                float score = Mathf.Sqrt(entryDistSqr) + Mathf.Sqrt(FlatDistSqr(exitPos, destination)) * 0.5f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = r;
                }
            }
            catch
            {
            }
        }

        return best;
    }

    public static string GetBlueprintsDebugSummary(Vector3 baseOrigin)
    {
        RefreshBlueprintsNow();
        var sb = new StringBuilder();
        int activeCount = 0;

        int staticCount = 0;
        int sysCount = 0;
        try { staticCount = StructureCraftingNode.StructureNodes?.Count ?? 0; } catch { }
        try
        {
            if (StructureCraftingSystem.TryGetInstance(out var sys) && sys?._activeStructureNodes != null)
            {
                sysCount = sys._activeStructureNodes.Count;
            }
        }
        catch { }

        for (int i = 0; i < BlueprintNodes.Count; i++)
        {
            var n = BlueprintNodes[i];
            if (!IsPlacedActiveBlueprint(n)) continue;
            bool complete = IsBlueprintCompleteSafe(n);
            if (complete) continue;

            activeCount++;
            bool hasNext = TryGetNextBlueprintIngredient(n, out int nextId, out Vector3 piecePos);
            Vector3 nodePos = n.transform.position;
            float nodeFlat = Mathf.Sqrt(FlatDistSqr(nodePos, baseOrigin));
            float pieceFlat = Mathf.Sqrt(FlatDistSqr(piecePos, baseOrigin));
            int linkCount = 0;
            try { linkCount = n._craftingIngredientLinks?.Count ?? 0; } catch { }

            sb.Append($" | {n.gameObject.name}(id={n.GetInstanceID()}, nodeFlat={nodeFlat:F1}m, pieceFlat={pieceFlat:F1}m, dy={nodePos.y - baseOrigin.y:+0.0;-0.0}m, hasNext={hasNext}:{nextId}, complete={complete}, links={linkCount})");
        }

        return $"StaticNodes={staticCount}, SysNodes={sysCount}, CachedNodes={BlueprintNodes.Count}, ActiveBlueprints={activeCount}, CachedRamps={Ramps.Count}{sb}";
    }

    private static float FlatDistSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    private static bool IsTemplatePrefab(GameObject go)
    {
        if (go == null || !go.scene.IsValid()) return true;
        if (go.scene.name == "DontDestroyOnLoad")
        {
            if (!go.activeInHierarchy) return true;
            if (BoltNetwork.isServer || BoltNetwork.isClient)
            {
                var e = go.GetComponent<BoltEntity>();
                return e == null || !e.isAttached;
            }
            return false;
        }
        return false;
    }
}
