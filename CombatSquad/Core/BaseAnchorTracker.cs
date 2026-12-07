using CombatSquad.Data;
using CombatSquad.Network;
using Construction;
using Pathfinding;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Crafting.Structures;
using Sons.Physics;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Core;

public static class BaseAnchorTracker
{
    private static bool _hasBase;
    private static Vector3 _basePosition;
    private static float _lastSleepRecordTime = -10f;

    public static bool HasBase => _hasBase;
    public static Vector3 BasePosition => _basePosition;

    public static void Reset()
    {
        _hasBase = false;
        _basePosition = Vector3.zero;
        _lastSleepRecordTime = -10f;
    }

    public static void LoadFromSave(SquadSaveData data)
    {
        if (data == null || !data.HasLastSleptBase)
        {
            Reset();
            return;
        }

        _hasBase = true;
        _basePosition = new Vector3(data.LastSleptX, data.LastSleptY, data.LastSleptZ);
    }

    public static void WriteToSave(SquadSaveData data)
    {
        if (data == null) return;
        data.HasLastSleptBase = _hasBase;
        data.LastSleptX = _basePosition.x;
        data.LastSleptY = _basePosition.y;
        data.LastSleptZ = _basePosition.z;
    }

    public static void ApplyClientSync(bool hasBase, Vector3 pos)
    {
        _hasBase = hasBase;
        _basePosition = pos;
    }

    public static void OnPlayerSlept()
    {
        if (BoltNetwork.isClient) return;
        if (LocalPlayer.Transform == null || !LocalPlayer.IsInWorld) return;
        if (Time.time - _lastSleepRecordTime < 2.0f) return;

        _lastSleepRecordTime = Time.time;
        Vector3 pos = LocalPlayer.Transform.position;
        if (WaterUtilities.WorldPositionDepthInWater(pos, false) > 0.25f) return;

        _hasBase = true;
        _basePosition = pos;
        SquadManager.UpdateAnchoredSoldiersToBase(pos);
        SquadManager.BroadcastCurrentSquad();
        SquadNet.ShowLocalHudMessage("Base home saved to your sleeping shelter!");
        RLog.Msg($"[CombatSquad] BaseAnchorTracker: LastSleptBase updated to {pos}.");
    }

    public static void SetManualBase(Vector3 pos)
    {
        if (BoltNetwork.isClient) return;
        _hasBase = true;
        _basePosition = pos;
        RLog.Msg($"[CombatSquad] BaseAnchorTracker: Manual base set to {pos}.");
    }

    public static Vector3 GetBaseOrFallback(Vector3 fallback) => _hasBase ? _basePosition : fallback;

    public static bool TryFindSafeBaseSpawnPoint(Vector3 basePos, int slotIndex, out Vector3 spawnPos)
    {
        float baseAngle = (System.Math.Abs(slotIndex) % 9) * (Mathf.PI * 2f / 9f);
        var terrain = Terrain.activeTerrain;

        if (terrain != null)
        {
            float terrainY = terrain.SampleHeight(basePos) + terrain.transform.position.y;
            if (basePos.y > terrainY + 1.8f && AstarPath.active != null)
            {
                for (int attempt = 0; attempt < 9; attempt++)
                {
                    float ang = baseAngle + attempt * (Mathf.PI * 2f / 9f);
                    float rad = 3.5f + (attempt % 3) * 3.0f;
                    Vector3 groundCandidate = new(
                        basePos.x + Mathf.Cos(ang) * rad,
                        terrainY,
                        basePos.z + Mathf.Sin(ang) * rad);

                    try
                    {
                        var nn = AstarPath.active.GetNearest(groundCandidate, NNConstraint.Walkable);
                        if (nn.node != null && Mathf.Abs(nn.position.y - terrainY) <= 2.0f)
                        {
                            Vector3 navPos = nn.position + Vector3.up * 0.08f;
                            if (WaterUtilities.WorldPositionDepthInWater(navPos, false) <= 0.15f &&
                                HasHeadroom(navPos, 1.85f))
                            {
                                spawnPos = navPos;
                                return true;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        for (int attempt = 0; attempt < 9; attempt++)
        {
            float ang = baseAngle + attempt * (Mathf.PI * 2f / 9f);
            float rad = 2.4f + (attempt % 3) * 0.9f;
            Vector3 candidate = basePos + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);

            if (TrySampleSolidGround(candidate, basePos.y, terrain, out float groundY) &&
                Mathf.Abs(groundY - basePos.y) <= 1.6f)
            {
                Vector3 floorPos = new(candidate.x, groundY + 0.08f, candidate.z);
                if (WaterUtilities.WorldPositionDepthInWater(floorPos, false) <= 0.15f &&
                    HasHeadroom(floorPos, 1.80f))
                {
                    spawnPos = floorPos;
                    return true;
                }
            }
        }

        if (AstarPath.active != null)
        {
            try
            {
                var nn = AstarPath.active.GetNearest(basePos, NNConstraint.Walkable);
                if (nn.node != null && Vector3.SqrMagnitude(nn.position - basePos) <= 100f)
                {
                    Vector3 navPos = nn.position + Vector3.up * 0.08f;
                    if (WaterUtilities.WorldPositionDepthInWater(navPos, false) <= 0.15f)
                    {
                        spawnPos = navPos;
                        return true;
                    }
                }
            }
            catch
            {
            }
        }

        if (terrain != null)
        {
            float ty = terrain.SampleHeight(basePos) + terrain.transform.position.y;
            Vector3 tPos = new(basePos.x, ty + 0.08f, basePos.z);
            if (WaterUtilities.WorldPositionDepthInWater(tPos, false) <= 0.15f)
            {
                spawnPos = tPos;
                return true;
            }
        }

        spawnPos = basePos;
        return false;
    }

    public static bool TryFindBlueprintWorkSpot(Vector3 piecePos, StructureCraftingNode blueprint, out Vector3 workSpot)
    {
        float baseRadius = 2.2f;
        if (blueprint != null && Vector3.SqrMagnitude(piecePos - blueprint.transform.position) <= 0.04f)
        {
            try
            {
                float diameter = System.Math.Max(1.0f, blueprint.GetMaxDiameter());
                baseRadius = Mathf.Clamp(diameter * 0.5f + 0.9f, 2.2f, 4.5f);
            }
            catch
            {
            }
        }

        var terrain = Terrain.activeTerrain;
        float[] rings = { baseRadius, baseRadius + 1.1f };

        for (int r = 0; r < rings.Length; r++)
        {
            float rad = rings[r];
            for (int i = 0; i < 8; i++)
            {
                float ang = i * (Mathf.PI * 2f / 8f);
                Vector3 candidate = piecePos + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                if (TrySampleSolidGround(candidate, piecePos.y, terrain, out float y) &&
                    Mathf.Abs(y - piecePos.y) <= 1.8f)
                {
                    Vector3 spot = new(candidate.x, y + 0.08f, candidate.z);
                    if (WaterUtilities.WorldPositionDepthInWater(spot, false) <= 0.25f &&
                        HasHeadroom(spot, 1.80f))
                    {
                        workSpot = spot;
                        return true;
                    }
                }
            }
        }

        if (AstarPath.active != null)
        {
            try
            {
                var nn = AstarPath.active.GetNearest(piecePos, NNConstraint.Walkable);
                if (nn.node != null)
                {
                    float dx = nn.position.x - piecePos.x;
                    float dz = nn.position.z - piecePos.z;
                    if (dx * dx + dz * dz <= 25f && Mathf.Abs(nn.position.y - piecePos.y) <= 2.5f)
                    {
                        workSpot = nn.position + Vector3.up * 0.08f;
                        return true;
                    }
                }
            }
            catch
            {
            }
        }

        workSpot = piecePos + Vector3.up * 0.1f;
        return false;
    }

    internal static bool IsInvalidSpawnSurfaceHit(RaycastHit hit, float maxSurfaceY)
    {
        var col = hit.collider;
        if (col == null || col.isTrigger) return true;
        if (hit.point.y > maxSurfaceY) return true;
        if (hit.normal.y < 0.72f) return true;
        if (col.GetComponentInParent<VailActor>() != null) return true;
        if (col.GetComponentInParent<SolarPanelStructure>() != null ||
            col.GetComponentInParent<ElectricDeviceStructure>() != null ||
            col.GetComponentInParent<FenceStructure>() != null ||
            col.GetComponentInParent<DeckRailStructure>() != null)
        {
            return true;
        }
        return false;
    }

    internal static bool HasHeadroom(Vector3 footPos, float height)
    {
        float dist = height - 0.25f;
        if (dist <= 0.1f) return true;
        var hits = Physics.RaycastAll(footPos + Vector3.up * 0.25f, Vector3.up, dist, ~0, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return true;

        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i].collider;
            if (col == null || col.isTrigger) continue;
            if (col.GetComponentInParent<VailActor>() != null) continue;
            return false;
        }
        return true;
    }

    private static bool TrySampleSolidGround(Vector3 candidate, float refY, Terrain terrain, out float groundY)
    {
        Vector3 high = new(candidate.x, refY + 1.15f, candidate.z);
        var hits = Physics.RaycastAll(high, Vector3.down, 14f, ~0, QueryTriggerInteraction.Ignore);
        float bestY = float.MinValue;
        bool found = false;
        float maxSurfaceY = refY + 0.65f;

        if (hits != null)
        {
            for (int i = 0; i < hits.Length; i++)
            {
                if (IsInvalidSpawnSurfaceHit(hits[i], maxSurfaceY)) continue;
                Vector3 foot = new(candidate.x, hits[i].point.y, candidate.z);
                if (!HasHeadroom(foot, 1.80f)) continue;
                if (hits[i].point.y > bestY)
                {
                    bestY = hits[i].point.y;
                    found = true;
                }
            }
        }

        if (found)
        {
            groundY = bestY;
            return true;
        }

        if (terrain != null)
        {
            groundY = terrain.SampleHeight(candidate) + terrain.transform.position.y;
            return Mathf.Abs(groundY - refY) < 12f;
        }

        groundY = refY;
        return false;
    }
}
