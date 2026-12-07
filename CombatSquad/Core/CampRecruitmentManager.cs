using System.Collections;
using CombatSquad.Config;
using CombatSquad.Data;
using CombatSquad.Network;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Ai.Vail.StimuliTypes;
using Sons.Physics;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Core;

public static class CampRecruitmentManager
{
    public readonly struct CampSiteEntry
    {
        public readonly int CampId;
        public readonly Vector3 Position;
        public readonly string Label;

        public CampSiteEntry(int campId, Vector3 position, string label)
        {
            CampId = campId;
            Position = position;
            Label = label;
        }
    }

    private const float CampScanDelaySeconds = 3.0f;
    private const float DiscoveryRadiusSqr = 75f * 75f;
    private const float MinDistanceFromBaseSqr = 40f * 40f;
    private const float CampDedupRadiusSqr = 35f * 35f;

    private static readonly List<CampSiteEntry> WorldCamps = new();
    private static readonly HashSet<int> ClaimedCampIds = new();
    private static readonly HashSet<int> SpawnedPendingCampIds = new();
    private static bool _scanScheduled;
    private static bool _scanned;

    public static int DiscoveredCampCount => WorldCamps.Count;
    public static int ClaimedCampCount => ClaimedCampIds.Count;

    public static void Reset()
    {
        WorldCamps.Clear();
        ClaimedCampIds.Clear();
        SpawnedPendingCampIds.Clear();
        _scanScheduled = false;
        _scanned = false;
    }

    public static void LoadFromSave(SquadSaveData data)
    {
        ClaimedCampIds.Clear();
        SpawnedPendingCampIds.Clear();
        if (data?.ClaimedCampIds == null) return;

        for (int i = 0; i < data.ClaimedCampIds.Count; i++)
        {
            ClaimedCampIds.Add(data.ClaimedCampIds[i]);
        }

        if (data.Members != null)
        {
            for (int i = 0; i < data.Members.Count; i++)
            {
                var r = data.Members[i];
                if (r != null && r.OriginCampId != -1)
                {
                    if (r.IsPendingRescue)
                    {
                        SpawnedPendingCampIds.Add(r.OriginCampId);
                    }
                    else
                    {
                        ClaimedCampIds.Add(r.OriginCampId);
                    }
                }
            }
        }
    }

    public static void WriteToSave(SquadSaveData data)
    {
        if (data == null) return;
        data.ClaimedCampIds.Clear();
        foreach (int id in ClaimedCampIds)
        {
            data.ClaimedCampIds.Add(id);
        }
    }

    public static void MarkCampClaimed(int campId)
    {
        if (campId == -1) return;
        SpawnedPendingCampIds.Remove(campId);
        ClaimedCampIds.Add(campId);
    }

    public static void ReleasePendingCamp(int campId)
    {
        if (campId != -1) SpawnedPendingCampIds.Remove(campId);
    }

    public static void ScheduleCampScan()
    {
        if (BoltNetwork.isClient || _scanScheduled) return;
        _scanScheduled = true;
        ScanCampsRoutine().RunCoro();
    }

    private static IEnumerator ScanCampsRoutine()
    {
        yield return new WaitForSeconds(CampScanDelaySeconds);
        ScanWorldCamps();
    }

    public static void ScanWorldCamps()
    {
        if (BoltNetwork.isClient) return;

        WorldCamps.Clear();

        try
        {
            var campStimuli = UnityEngine.Object.FindObjectsOfType<CampSiteStimuli>();
            if (campStimuli != null)
            {
                for (int i = 0; i < campStimuli.Length; i++)
                {
                    var cs = campStimuli[i];
                    if (cs == null || !cs.gameObject.activeInHierarchy) continue;
                    TryRegisterCampSite(cs.transform.position, "Abandoned Camp");
                }
            }

            if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
            {
                var zones = sim.GetVailZones();
                if (zones != null)
                {
                    for (int i = 0; i < zones.Count; i++)
                    {
                        var z = zones[i];
                        if (z == null) continue;
                        var zType = z.ZoneType();
                        if (zType != VailZoneId.CannibalVillage && zType != VailZoneId.Bunker) continue;

                        Vector3 center = z.GetCenterPosition();
                        // Pick an edge offset outside walls/tents so stranded survivors stand cleanly outdoors
                        Vector3 edgePos = center + new Vector3(14f, 0f, 10f);
                        string label = zType == VailZoneId.CannibalVillage ? "Abandoned Village" : "Bunker Camp";
                        TryRegisterCampSite(edgePos, label);
                    }
                }
            }

            _scanned = true;
            RLog.Msg($"[CombatSquad] CampRecruitmentManager scanned {WorldCamps.Count} world camp site(s) ({ClaimedCampIds.Count} claimed).");
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] Camp scan error: " + e.Message);
        }
    }

    private static void TryRegisterCampSite(Vector3 pos, string label)
    {
        if (pos == Vector3.zero) return;
        if (WaterUtilities.WorldPositionDepthInWater(pos, false) > 0.20f) return;

        for (int i = 0; i < WorldCamps.Count; i++)
        {
            if (FlatDistSqr(WorldCamps[i].Position, pos) < CampDedupRadiusSqr)
            {
                return;
            }
        }

        int campId = ComputeDeterministicCampId(pos);
        WorldCamps.Add(new CampSiteEntry(campId, pos, label));
    }

    public static void Tick(VailWorldSimulation sim)
    {
        if (BoltNetwork.isClient || !_scanned || sim == null) return;
        if (WorldCamps.Count == 0) return;

        if (SquadManager.GetSquadCount() >= SquadConfig.GetMaxCompanions()) return;
        if (SquadManager.HasPendingCampRescue()) return;

        for (int i = 0; i < WorldCamps.Count; i++)
        {
            var camp = WorldCamps[i];
            if (ClaimedCampIds.Contains(camp.CampId) || SpawnedPendingCampIds.Contains(camp.CampId))
            {
                continue;
            }

            if (BaseAnchorTracker.HasBase &&
                FlatDistSqr(camp.Position, BaseAnchorTracker.BasePosition) < MinDistanceFromBaseSqr)
            {
                continue;
            }

            if (!IsAnyPlayerNear(camp.Position, DiscoveryRadiusSqr))
            {
                continue;
            }

            if (SquadManager.TrySpawnCampRecruit(camp.CampId, camp.Position, camp.Label))
            {
                SpawnedPendingCampIds.Add(camp.CampId);
                return;
            }
        }
    }

    private static bool IsAnyPlayerNear(Vector3 pos, float maxDistSqr)
    {
        if (LocalPlayer.Transform != null && FlatDistSqr(LocalPlayer.Transform.position, pos) <= maxDistSqr)
        {
            return true;
        }

        if (PlayerTracker.Instance?.AllPlayers != null)
        {
            var list = PlayerTracker.Instance.AllPlayers;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p != null && FlatDistSqr(p.transform.position, pos) <= maxDistSqr)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static string GetCampSummary()
    {
        return $"Camps discovered: {WorldCamps.Count}, Claimed: {ClaimedCampIds.Count}, Active pending rescues: {SpawnedPendingCampIds.Count}";
    }

    private static int ComputeDeterministicCampId(Vector3 pos)
    {
        int gx = Mathf.RoundToInt(pos.x / 10f);
        int gz = Mathf.RoundToInt(pos.z / 10f);
        unchecked
        {
            int h = (gx * 73856093) ^ (gz * 19349663);
            return h == -1 ? -2 : h;
        }
    }

    private static float FlatDistSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
}
