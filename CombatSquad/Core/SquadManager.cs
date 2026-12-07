using System.Collections;
using System.Text;
using CombatSquad.Config;
using CombatSquad.Data;
using CombatSquad.Network;
using CombatSquad.Roles;
using CombatSquad.UI;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Areas;
using Sons.Gameplay;
using Sons.Physics;
using Sons.Wearable.Armour;
using Sons.Wearable.Clothing;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Core;

public static class SquadManager
{
    private const int MinRobbyPoolCapacity = 10;
    private const float MissingGraceSeconds = 60f;

    private static readonly string[] Callsigns =
    {
        "Alpha", "Bravo", "Charlie", "Delta", "Echo",
        "Foxtrot", "Golf", "Hotel", "India"
    };

    private static readonly List<CompanionMember> Members = new();
    private static readonly List<CompanionRecord> PendingLoadRecords = new();
    private static readonly List<CompanionRecord> ClientMirrorRecords = new();

    private static readonly HashSet<IntPtr> ControlledActorPointers = new();
    private static readonly HashSet<IntPtr> FriendlyActorPointers = new();
    private static readonly HashSet<IntPtr> InvulnerableBuilderPointers = new();
    private static readonly HashSet<int> RecruitedSoldierIds = new();
    private static readonly Dictionary<int, CompanionRecord> ClientRecordById = new();

    private static bool _needsRestore;
    private static float _restoreStartTime = -1f;
    private static float _nextFriendlyRefreshTime;
    private static int _debugRunId;

    public static IReadOnlyList<CompanionMember> ActiveMembers => Members;
    public static IReadOnlyList<CompanionRecord> ClientMirrors => ClientMirrorRecords;

    public static void Reset()
    {
        for (int i = 0; i < Members.Count; i++) Members[i].ReleaseControlPointer();
        Members.Clear();
        PendingLoadRecords.Clear();
        ClientMirrorRecords.Clear();
        ClientRecordById.Clear();
        RecruitedSoldierIds.Clear();
        ControlledActorPointers.Clear();
        FriendlyActorPointers.Clear();
        InvulnerableBuilderPointers.Clear();
        _needsRestore = false;
        _restoreStartTime = -1f;
        _nextFriendlyRefreshTime = 0f;
    }

    public static void SetControlledPointer(IntPtr ptr, bool active)
    {
        if (ptr == IntPtr.Zero) return;
        if (active) ControlledActorPointers.Add(ptr);
        else ControlledActorPointers.Remove(ptr);
    }

    public static bool IsActorModControlled(IntPtr ptr) =>
        ptr != IntPtr.Zero && ControlledActorPointers.Contains(ptr);

    public static bool IsInvulnerableBuilder(IntPtr ptr) =>
        ptr != IntPtr.Zero && InvulnerableBuilderPointers.Contains(ptr);

    public static bool IsFriendlyActor(VailActor actor)
    {
        if (actor == null) return false;
        if (FriendlyActorPointers.Contains(actor.Pointer)) return true;

        var t = actor.TypeId;
        return t == VailActorTypeId.Robby ||
               t == VailActorTypeId.PlayerRobby ||
               t == VailActorTypeId.Virginia ||
               t == VailActorTypeId.Timmy;
    }

    public static bool IsRecruitedSquadSoldier(int uniqueId) =>
        uniqueId != 0 && RecruitedSoldierIds.Contains(uniqueId);

    private static void RefreshRecruitedSoldierIds()
    {
        RecruitedSoldierIds.Clear();
        if (BoltNetwork.isClient)
        {
            for (int i = 0; i < ClientMirrorRecords.Count; i++)
            {
                var r = ClientMirrorRecords[i];
                if (r != null && !r.IsPendingRescue) RecruitedSoldierIds.Add(r.UniqueId);
            }
            return;
        }

        for (int i = 0; i < Members.Count; i++)
        {
            var r = Members[i].Record;
            if (r != null && !r.IsPendingRescue) RecruitedSoldierIds.Add(r.UniqueId);
        }
    }

    public static void LoadSaveData(SquadSaveData data)
    {
        if (BoltNetwork.isClient) return;

        Reset();
        BaseAnchorTracker.LoadFromSave(data);
        CampRecruitmentManager.LoadFromSave(data);

        if (data?.Members != null)
        {
            for (int i = 0; i < data.Members.Count; i++)
            {
                var r = data.Members[i];
                if (r != null && r.UniqueId != 0)
                {
                    if (r.RaceIndex < 0) r.RaceIndex = i % 8;

                    // Migrate legacy v0.1-v0.3 roles/orders cleanly to v0.4.0 2-role model
                    if ((int)r.Role > 1)
                    {
                        r.Role = SquadRole.Soldier;
                    }
                    if ((int)r.Order > 1)
                    {
                        r.Order = r.Role == SquadRole.Builder ? SquadOrder.StayAtBase : SquadOrder.Accompany;
                    }

                    PendingLoadRecords.Add(r);
                }
            }
        }

        _needsRestore = PendingLoadRecords.Count > 0;
        _restoreStartTime = -1f;
        RLog.Msg($"[CombatSquad] Loaded {PendingLoadRecords.Count} companion record(s) from save (HasSleptBase={BaseAnchorTracker.HasBase}).");
    }

    public static SquadSaveData ExportSaveData()
    {
        var data = new SquadSaveData { Version = 4 };
        BaseAnchorTracker.WriteToSave(data);
        CampRecruitmentManager.WriteToSave(data);

        if (_needsRestore)
        {
            for (int i = 0; i < PendingLoadRecords.Count; i++)
                data.Members.Add(PendingLoadRecords[i]);
            return data;
        }

        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            var rec = m.Record;
            if (m.LiveActor != null && !m.LiveActor.IsDead())
            {
                Vector3 p = m.LiveActor.Position();
                rec.HasSavedPos = true;
                rec.SavedPosX = p.x;
                rec.SavedPosY = p.y;
                rec.SavedPosZ = p.z;
            }
            else if (m.WorldActor != null && !m.WorldActor._removed)
            {
                Vector3 p = m.WorldActor._position;
                rec.HasSavedPos = true;
                rec.SavedPosX = p.x;
                rec.SavedPosY = p.y;
                rec.SavedPosZ = p.z;
            }
            data.Members.Add(rec);
        }
        return data;
    }

    public static void ApplyClientSnapshot(List<CompanionRecord> records)
    {
        ClientMirrorRecords.Clear();
        ClientRecordById.Clear();
        if (records == null) return;

        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            if (r == null) continue;
            ClientMirrorRecords.Add(r);
            ClientRecordById[r.UniqueId] = r;
        }
        RefreshRecruitedSoldierIds();
    }

    public static bool TryGetDisplayRecord(int uniqueId, out CompanionRecord record)
    {
        if (!BoltNetwork.isClient)
        {
            var m = FindMemberByUniqueId(uniqueId);
            if (m != null)
            {
                record = m.Record;
                return true;
            }
            record = null;
            return false;
        }

        return ClientRecordById.TryGetValue(uniqueId, out record);
    }

    public static int GetSquadCount() => BoltNetwork.isClient ? ClientMirrorRecords.Count : Members.Count;

    public static bool HasPendingCampRescue()
    {
        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].Record.IsPendingRescue && Members[i].Record.OriginCampId != -1)
            {
                return true;
            }
        }
        return false;
    }

    public static List<CompanionRecord> GetAllDisplayRecords()
    {
        if (BoltNetwork.isClient)
        {
            return new List<CompanionRecord>(ClientMirrorRecords);
        }

        var list = new List<CompanionRecord>(Members.Count);
        for (int i = 0; i < Members.Count; i++)
        {
            list.Add(Members[i].Record);
        }
        return list;
    }

    public static void BroadcastCurrentSquad()
    {
        if (!BoltNetwork.isServer) return;
        SquadNet.Event.BroadcastSync(BuildRecordSnapshot());
    }

    public static void EnsureRobbyPoolCapacity(VailActorPools pools)
    {
        if (pools == null || pools._poolsByType == null) return;

        var list = pools._poolsByType;
        for (int i = 0; i < list.Count; i++)
        {
            var pool = list[i];
            if (pool == null) continue;
            if ((pool.id == VailActorTypeId.Robby || pool.id == VailActorTypeId.PlayerRobby) &&
                pool.maxActive < MinRobbyPoolCapacity)
            {
                pool.maxActive = MinRobbyPoolCapacity;
            }
        }
    }

    public static void LocomotionTick(float dt)
    {
        if (BoltNetwork.isClient || Members.Count == 0) return;

        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            if (!m.IsModControlled || m.Record.IsPendingRescue || m.LiveActor == null || m.LiveActor.IsDead())
            {
                continue;
            }
            NavigationModule.TickFrameLocomotion(m, dt);
        }
    }

    public static void AiDecisionTick(float dt)
    {
        if (BoltNetwork.isClient || Members.Count == 0) return;
        if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null) return;

        if (Time.time >= _nextFriendlyRefreshTime)
        {
            _nextFriendlyRefreshTime = Time.time + 1.0f;
            RefreshFriendlyPointers();
        }

        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            if (m.LiveActor == null || m.LiveActor.IsDead() || m.Record.IsPendingRescue)
            {
                m.SetModControlled(false);
                continue;
            }

            m.SetModControlled(true);
            m.EnforceNativeSilence();

            if (CombatModule.TickDownedRecovery(m, dt))
            {
                continue;
            }

            bool takeControl = RoleBehaviorFactory.Get(m.Record.Role).Tick(m, dt);
            m.SetModControlled(takeControl);
        }
    }

    public static void SlowTick()
    {
        if (BoltNetwork.isClient) return;
        if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null) return;

        EnsureRobbyPoolCapacity(sim._actorPools);
        WorldCache.RefreshBlueprintsIfNeeded();
        WorldCache.RefreshDoorsIfNeeded();
        DoorController.TickAutoCloseGates();

        if (_needsRestore)
        {
            RestorePendingMembers(sim);
            return;
        }

        CampRecruitmentManager.Tick(sim);

        bool changed = false;
        for (int i = Members.Count - 1; i >= 0; i--)
        {
            var member = Members[i];
            member.TryResolve(sim);

            if (member.IsPermanentlyDead())
            {
                RLog.Msg($"[CombatSquad] Removing fallen member {member.Record.Callsign} (UniqueId={member.Record.UniqueId}).");
                member.ReleaseControlPointer();
                member.ClearGpsLocator(sim);
                CampRecruitmentManager.ReleasePendingCamp(member.Record.OriginCampId);
                Members.RemoveAt(i);
                changed = true;
                continue;
            }

            if (member.WorldActor == null && member.MissingSince > 0f && Time.time - member.MissingSince > MissingGraceSeconds)
            {
                RLog.Warning($"[CombatSquad] Member {member.Record.Callsign} missing > {MissingGraceSeconds}s; pruning record.");
                member.ReleaseControlPointer();
                Members.RemoveAt(i);
                changed = true;
            }
        }

        if (changed)
        {
            RefreshRecruitedSoldierIds();
            RefreshFriendlyPointers();
            BroadcastCurrentSquad();
        }
    }

    private static void RefreshFriendlyPointers()
    {
        FriendlyActorPointers.Clear();
        InvulnerableBuilderPointers.Clear();

        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            if (m.LiveActor == null) continue;
            FriendlyActorPointers.Add(m.LiveActor.Pointer);
            if (m.IsInvulnerableBuilder)
            {
                InvulnerableBuilderPointers.Add(m.LiveActor.Pointer);
            }
        }
    }

    private static void RestorePendingMembers(VailWorldSimulation sim)
    {
        if (!LocalPlayer.IsInWorld || LocalPlayer.Transform == null) return;
        if (_restoreStartTime < 0f) _restoreStartTime = Time.time;

        bool reattachedAny = false;
        for (int i = PendingLoadRecords.Count - 1; i >= 0; i--)
        {
            var rec = PendingLoadRecords[i];
            var ws = sim.FindWorldActor(rec.UniqueId);
            if (ws != null && !ws._removed)
            {
                ws._alwaysRelevant = true;
                sim.RemoveActorFromFamily(ws);
                var member = new CompanionMember(rec, ws);
                Members.Add(member);
                member.TryResolve(sim);
                PendingLoadRecords.RemoveAt(i);
                FinalizeRestoredState(member).RunCoro();
                reattachedAny = true;
            }
        }

        const float RestoreRespawnDelay = 3.0f;
        bool respawnedAny = false;
        if (PendingLoadRecords.Count > 0 && Time.time - _restoreStartTime >= RestoreRespawnDelay)
        {
            for (int i = PendingLoadRecords.Count - 1; i >= 0; i--)
            {
                var rec = PendingLoadRecords[i];
                if (RespawnSavedMember(sim, rec))
                {
                    PendingLoadRecords.RemoveAt(i);
                    respawnedAny = true;
                }
            }
            PendingLoadRecords.Clear();
            _needsRestore = false;
        }
        else if (PendingLoadRecords.Count == 0)
        {
            _needsRestore = false;
        }

        if (reattachedAny || respawnedAny || !_needsRestore)
        {
            RefreshRecruitedSoldierIds();
            RefreshFriendlyPointers();
            BroadcastCurrentSquad();
        }
    }

    private static bool RespawnSavedMember(VailWorldSimulation sim, CompanionRecord rec)
    {
        if (sim == null || rec == null || LocalPlayer.Transform == null) return false;

        EnsureRobbyPoolCapacity(sim._actorPools);

        var spawnType = (rec.IsPlayerModel || SquadConfig.UseSoldierBody.Value) &&
                        sim.GetPrefabForActorType(VailActorTypeId.PlayerRobby) != null
            ? VailActorTypeId.PlayerRobby
            : VailActorTypeId.Robby;

        Vector3 leaderPos = LocalPlayer.Transform.position;
        Vector3 spawnPos;
        if (rec.IsPendingRescue)
        {
            spawnPos = rec.HasSavedPos
                ? new Vector3(rec.SavedPosX, rec.SavedPosY, rec.SavedPosZ)
                : (rec.HasAnchor ? new Vector3(rec.AnchorX, rec.AnchorY, rec.AnchorZ) : leaderPos);
        }
        else if (rec.Role == SquadRole.Builder || rec.Order == SquadOrder.StayAtBase)
        {
            Vector3 anchor = rec.HasAnchor
                ? new Vector3(rec.AnchorX, rec.AnchorY, rec.AnchorZ)
                : BaseAnchorTracker.GetBaseOrFallback(leaderPos);
            if (!BaseAnchorTracker.TryFindSafeBaseSpawnPoint(anchor, rec.OutfitIndex, out spawnPos))
            {
                spawnPos = rec.HasSavedPos
                    ? new Vector3(rec.SavedPosX, rec.SavedPosY, rec.SavedPosZ)
                    : leaderPos;
            }
        }
        else
        {
            if (!TryFindSpawnPoint(leaderPos, 2.5f, 6.5f, out spawnPos))
            {
                spawnPos = rec.HasSavedPos
                    ? new Vector3(rec.SavedPosX, rec.SavedPosY, rec.SavedPosZ)
                    : leaderPos;
            }
        }

        var existingIds = SnapshotActorIds(sim, spawnType);
        VailWorldSimulation.InstantSpawnActor(
            spawnType,
            spawnPos,
            Quaternion.identity,
            Sons.Ai.Vail.State.World,
            AreaMask.None,
            0);

        var ws = FindNewlySpawnedActor(sim, spawnType, existingIds);
        if (ws == null)
        {
            RLog.Warning($"[CombatSquad] Failed to respawn saved companion {rec.Callsign} ({spawnType}).");
            return false;
        }

        ws._alwaysRelevant = true;
        sim.RemoveActorFromFamily(ws);
        rec.UniqueId = ws.UniqueId;

        var member = new CompanionMember(rec, ws);
        Members.Add(member);
        member.TryResolve(sim);
        FinalizeRestoredState(member).RunCoro();

        RLog.Msg($"[CombatSquad] Respawned saved companion {rec.Callsign} ({rec.Role}, UniqueId={rec.UniqueId}) at {spawnPos}.");
        return true;
    }

    public static bool TrySpawnCampRecruit(int campId, Vector3 campCenter, string campLabel)
    {
        if (BoltNetwork.isClient) return false;
        if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null) return false;
        if (Members.Count >= SquadConfig.GetMaxCompanions()) return false;

        if (!TryFindSpawnPoint(campCenter, 2f, 8f, out var spawnPos))
        {
            return false;
        }

        var member = SpawnMemberInternal(
            sim,
            spawnPos,
            lookAtPos: campCenter + Vector3.forward,
            instant: false,
            initialRole: SquadRole.Soldier,
            initialOrder: SquadOrder.Accompany,
            originCampId: campId,
            anchorPos: BaseAnchorTracker.GetBaseOrFallback(spawnPos));

        if (member == null) return false;

        SquadNet.BroadcastGlobalMessage($"Stranded survivor ({member.Record.Callsign}) spotted at {campLabel} — help them up with [E]!");
        RLog.Msg($"[CombatSquad] Spawned camp recruit {member.Record.Callsign} (CampId={campId}) at {spawnPos}.");
        return true;
    }

    public static void HandleRecruitRequest(
        Vector3 origin,
        ulong requesterPlayerId,
        bool instant,
        SquadRole initialRole = SquadRole.Soldier)
    {
        if (BoltNetwork.isClient) return;

        if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null)
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, "World simulation not ready.");
            return;
        }

        int maxCompanions = SquadConfig.GetMaxCompanions();
        if (Members.Count >= maxCompanions)
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, $"Squad is full ({Members.Count}/{maxCompanions}).");
            return;
        }

        if (!TryFindSpawnPoint(origin, instant ? 3.5f : 8f, instant ? 6.5f : 14f, out var spawnPos))
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, "No dry ground nearby for a recruit spawn.");
            return;
        }

        Vector3 anchorPos = BaseAnchorTracker.GetBaseOrFallback(origin);
        var order = initialRole == SquadRole.Builder ? SquadOrder.StayAtBase : SquadOrder.Accompany;

        var member = SpawnMemberInternal(
            sim,
            spawnPos,
            lookAtPos: origin,
            instant: instant,
            initialRole: initialRole,
            initialOrder: order,
            originCampId: -1,
            anchorPos: anchorPos);

        if (member == null)
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, "Failed to spawn squad member.");
            return;
        }

        string roleName = SquadRoleInfo.DisplayName(initialRole);
        string msg = instant
            ? $"{member.Record.Callsign} ({roleName}) joined your squad ({Members.Count}/{maxCompanions})."
            : $"Injured survivor ({member.Record.Callsign}) spotted nearby — hold [E] to recruit!";
        SquadNet.Event.SendFeedback(requesterPlayerId, msg);
    }

    private static CompanionMember SpawnMemberInternal(
        VailWorldSimulation sim,
        Vector3 spawnPos,
        Vector3 lookAtPos,
        bool instant,
        SquadRole initialRole,
        SquadOrder initialOrder,
        int originCampId,
        Vector3 anchorPos)
    {
        EnsureRobbyPoolCapacity(sim._actorPools);

        bool useSoldierPrefab = SquadConfig.UseSoldierBody.Value &&
                                sim.GetPrefabForActorType(VailActorTypeId.PlayerRobby) != null;
        var spawnType = useSoldierPrefab ? VailActorTypeId.PlayerRobby : VailActorTypeId.Robby;

        var existingIds = SnapshotActorIds(sim, spawnType);
        var toOrigin = lookAtPos - spawnPos;
        toOrigin.y = 0f;
        var spawnRot = toOrigin.sqrMagnitude > 0.01f
            ? Quaternion.LookRotation(toOrigin.normalized)
            : Quaternion.identity;

        VailWorldSimulation.InstantSpawnActor(
            spawnType,
            spawnPos,
            spawnRot,
            Sons.Ai.Vail.State.World,
            AreaMask.None,
            0);

        var spawnedWs = FindNewlySpawnedActor(sim, spawnType, existingIds);
        if (spawnedWs == null)
        {
            RLog.Warning($"[CombatSquad] InstantSpawnActor({spawnType}) did not register a new WorldSimActor.");
            return null;
        }

        spawnedWs._alwaysRelevant = true;
        sim.RemoveActorFromFamily(spawnedWs);

        string callsign = PickNextCallsign();
        int outfitIdx = Members.Count + 1;
        int raceIdx = PickNextRaceIndex();

        var record = new CompanionRecord
        {
            UniqueId = spawnedWs.UniqueId,
            Callsign = callsign,
            OutfitIndex = outfitIdx,
            RaceIndex = raceIdx,
            Role = initialRole,
            Order = initialOrder,
            Weapon = WeaponStyle.RoleDefault,
            HasAnchor = true,
            AnchorX = anchorPos.x,
            AnchorY = anchorPos.y,
            AnchorZ = anchorPos.z,
            IsPendingRescue = !instant,
            IsPlayerModel = useSoldierPrefab,
            OriginCampId = originCampId
        };

        var member = new CompanionMember(record, spawnedWs);
        Members.Add(member);
        RefreshRecruitedSoldierIds();
        RefreshFriendlyPointers();

        FinalizeSpawnedMember(member, instant).RunCoro();
        BroadcastCurrentSquad();
        return member;
    }

    public static void OnRobbyHelpedUp(Robby robby, Transform helpingPlayer)
    {
        if (BoltNetwork.isClient || robby == null || robby._actor == null) return;

        int uid = robby._actor.UniqueId;
        var member = FindMemberByUniqueId(uid);
        if (member == null || !member.Record.IsPendingRescue) return;

        member.Record.IsPendingRescue = false;
        CampRecruitmentManager.MarkCampClaimed(member.Record.OriginCampId);
        RefreshRecruitedSoldierIds();
        RefreshFriendlyPointers();
        if (robby._shoulderTap != null) robby._shoulderTap.EnableShoulderTap(false);

        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            member.ApplyFullLoadout(sim);
        }

        BroadcastCurrentSquad();

        ulong helperPlayerId = SquadNet.Me;
        if (BoltNetwork.isServer && helpingPlayer != null)
        {
            var e = helpingPlayer.GetComponent<BoltEntity>();
            if (e != null && e.isAttached)
            {
                helperPlayerId = e.networkId.PackedValue;
            }
        }

        // Open the 3-button Post-Recruit Assignment Popup on the rescuing player
        SquadNet.Event.SendOpenRecruitChoice(helperPlayerId, member.Record.UniqueId, member.Record.Callsign);
    }

    public static void ApplyRecruitChoice(
        int uniqueId,
        SquadRole role,
        SquadOrder order,
        bool deployToBase,
        Vector3 fallbackPos,
        ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        m.Record.Role = role;
        m.Record.Order = role == SquadRole.Builder ? SquadOrder.StayAtBase : order;
        m.CombatTarget = null;
        m.IsHoldingAtGoal = false;
        m.HasCachedPost = false;

        Vector3 basePos = BaseAnchorTracker.GetBaseOrFallback(fallbackPos);
        m.SetAnchor(basePos);

        if (deployToBase && m.LiveActor != null && !m.LiveActor.IsDead())
        {
            if (Vector3.SqrMagnitude(m.LiveActor.Position() - basePos) > 225f &&
                BaseAnchorTracker.TryFindSafeBaseSpawnPoint(basePos, m.Record.OutfitIndex, out var safePos))
            {
                Vector3 face = basePos - safePos;
                face.y = 0f;
                Quaternion rot = face.sqrMagnitude > 0.01f ? Quaternion.LookRotation(face.normalized) : Quaternion.identity;
                m.LiveActor.SetPositionAndRotation(safePos, rot, true);
                m.ClearNavPath();
                NavigationModule.StopAtPost(m);
            }
        }

        RefreshFriendlyPointers();
        m.InvalidateLoadout();
        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            m.ApplyFullLoadout(sim);
        }

        BroadcastCurrentSquad();

        string destLabel = deployToBase
            ? (BaseAnchorTracker.HasBase ? "deployed to your Last Slept Base" : "stationed at base post")
            : "accompanying you";
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} assigned as {SquadRoleInfo.DisplayName(role)} ({destLabel}).");
    }

    public static void SetMemberRole(int uniqueId, SquadRole role, Vector3 anchorPos, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        m.Record.Role = role;
        m.Record.Order = role == SquadRole.Builder ? SquadOrder.StayAtBase : m.Record.Order;
        m.CombatTarget = null;
        m.IsHoldingAtGoal = false;
        m.HasCachedPost = false;
        m.RoleWorkTimer = 0f;

        Vector3 basePos = BaseAnchorTracker.GetBaseOrFallback(anchorPos);
        m.SetAnchor(basePos);

        RefreshFriendlyPointers();
        m.InvalidateLoadout();
        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            m.ApplyFullLoadout(sim);
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} role: {SquadRoleInfo.DisplayName(role)}.");
    }

    public static void SetMemberOrder(int uniqueId, SquadOrder order, Vector3 anchorPos, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        if (m.Record.Role == SquadRole.Builder)
        {
            m.Record.Order = SquadOrder.StayAtBase;
            SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} is a Builder and always stays at base.");
            BroadcastCurrentSquad();
            return;
        }

        m.Record.Order = order;
        m.CombatTarget = null;
        m.IsHoldingAtGoal = false;
        m.HasCachedPost = false;

        if (order == SquadOrder.StayAtBase && !m.Record.HasAnchor)
        {
            m.SetAnchor(BaseAnchorTracker.GetBaseOrFallback(anchorPos));
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign}: {SquadRoleInfo.OrderDisplayName(order)}.");
    }

    public static void SetMemberWeapon(int uniqueId, WeaponStyle weapon, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        m.Record.Weapon = weapon;
        if (m.Record.Role != SquadRole.Builder)
        {
            m.InvalidateLoadout();
            if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
            {
                m.ApplyFullLoadout(sim);
            }
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} weapon: {SquadRoleInfo.WeaponDisplayName(weapon)}.");
    }

    public static void SetAllSoldiersOrder(SquadOrder order, Vector3 leaderPos, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;

        int updated = 0;
        Vector3 basePos = BaseAnchorTracker.GetBaseOrFallback(leaderPos);
        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            if (m.Record.IsPendingRescue || m.Record.Role != SquadRole.Soldier) continue;

            m.Record.Order = order;
            m.CombatTarget = null;
            m.IsHoldingAtGoal = false;
            m.HasCachedPost = false;
            if (!m.Record.HasAnchor) m.SetAnchor(basePos);
            updated++;
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{updated} Soldier(s): {SquadRoleInfo.OrderDisplayName(order)}.");
    }

    public static void SetSquadBasePosition(Vector3 pos, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        BaseAnchorTracker.SetManualBase(pos);
        UpdateAnchoredSoldiersToBase(pos);
        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, "Squad Base Anchor updated to your current location.");
    }

    public static void SetBuilderRadius(float meters, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        SquadConfig.SetBuilderBaseRadius(meters);
        float actual = SquadConfig.GetBuilderBaseRadius();
        ResetAllBuildersNavigation(clearActiveBlueprint: false);
        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"Builder work radius set to {actual:F0}m.");
    }

    public static void SetBuilderAutoBuild(bool enabled, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        SquadConfig.SetBuilderAutoBuild(enabled);
        ResetAllBuildersNavigation(clearActiveBlueprint: true);
        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, enabled
            ? "Builders resumed (Auto-Build: ON)."
            : "Builders paused (Auto-Build: PAUSED).");
    }

    private static void ResetAllBuildersNavigation(bool clearActiveBlueprint)
    {
        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].Record.Role == SquadRole.Builder)
            {
                Members[i].IsHoldingAtGoal = false;
                Members[i].ClearNavPath();
                if (clearActiveBlueprint) Members[i].ActiveBlueprintId = 0;
            }
        }
    }

    public static void UpdateAnchoredSoldiersToBase(Vector3 basePos)
    {
        for (int i = 0; i < Members.Count; i++)
        {
            Members[i].SetAnchor(basePos);
        }
    }

    public static bool DismissByUniqueId(int uniqueId, ulong requesterId)
    {
        if (BoltNetwork.isClient) return false;
        VailWorldSimulation.TryGetInstance(out var sim);

        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].Record.UniqueId == uniqueId)
            {
                string callsign = Members[i].Record.Callsign;
                RemoveMemberEntity(Members[i], sim);
                Members.RemoveAt(i);
                RefreshRecruitedSoldierIds();
                RefreshFriendlyPointers();
                BroadcastCurrentSquad();
                SquadNet.Event.SendFeedback(requesterId, $"{callsign} dismissed from squad.");
                return true;
            }
        }
        return false;
    }

    public static int Dismiss(Vector3 referencePos, bool all)
    {
        if (BoltNetwork.isClient || Members.Count == 0) return 0;
        VailWorldSimulation.TryGetInstance(out var sim);

        if (all)
        {
            int count = Members.Count;
            for (int i = Members.Count - 1; i >= 0; i--)
            {
                RemoveMemberEntity(Members[i], sim);
            }
            Members.Clear();
            RefreshRecruitedSoldierIds();
            RefreshFriendlyPointers();
            BroadcastCurrentSquad();
            return count;
        }

        int bestIdx = -1;
        float bestDist = float.MaxValue;
        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            Vector3 p = m.LiveActor != null
                ? m.LiveActor.Position()
                : (m.WorldActor != null ? m.WorldActor._position : referencePos);
            float d = Vector3.SqrMagnitude(p - referencePos);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = i;
            }
        }

        if (bestIdx < 0) return 0;

        RemoveMemberEntity(Members[bestIdx], sim);
        Members.RemoveAt(bestIdx);
        RefreshRecruitedSoldierIds();
        RefreshFriendlyPointers();
        BroadcastCurrentSquad();
        return 1;
    }

    public static CompanionMember FindByCallsign(string callsign)
    {
        for (int i = 0; i < Members.Count; i++)
        {
            if (string.Equals(Members[i].Record.Callsign, callsign, StringComparison.OrdinalIgnoreCase))
            {
                return Members[i];
            }
        }
        return null;
    }

    public static VailActor FindLiveActorByUniqueId(int uniqueId)
    {
        var active = VailActorManager.GetActiveActors();
        if (active == null) return null;
        for (int i = 0; i < active.Length; i++)
        {
            var a = active[i];
            if (a != null && a.UniqueId == uniqueId) return a;
        }
        return null;
    }

    private static void RemoveMemberEntity(CompanionMember member, VailWorldSimulation sim)
    {
        if (member == null) return;
        member.ReleaseControlPointer();
        member.ClearGpsLocator(sim);

        if (member.LiveActor != null)
        {
            VailActorManager.RemoveActor(member.LiveActor);
        }

        if (sim != null && member.WorldActor != null && !member.WorldActor._removed)
        {
            sim.RemoveActor(member.WorldActor);
        }
    }

    private static IEnumerator FinalizeSpawnedMember(CompanionMember member, bool instant)
    {
        float deadline = Time.time + 3.5f;
        while (Time.time < deadline)
        {
            yield return null;

            if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null) yield break;

            if (member.TryResolve(sim) && member.LiveActor != null)
            {
                if (member.RobbyComponent != null)
                {
                    member.RobbyComponent.SetInjuredState(instant ? Robby.InjuredState.None : Robby.InjuredState.Injured);
                    if (instant && member.RobbyComponent._shoulderTap != null)
                    {
                        member.RobbyComponent._shoulderTap.EnableShoulderTap(false);
                    }
                }
                else if (!instant && member.LiveActor._animator != null)
                {
                    member.LiveActor._animator.SetBool("injured", true);
                }
                member.ApplyFullLoadout(sim);
                RefreshFriendlyPointers();
                yield break;
            }
        }
    }

    private static IEnumerator FinalizeRestoredState(CompanionMember member)
    {
        float deadline = Time.time + 5f;
        while (Time.time < deadline)
        {
            yield return null;

            if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null) yield break;

            if (member.TryResolve(sim) && member.LiveActor != null)
            {
                if (member.RobbyComponent != null)
                {
                    if (member.Record.IsPendingRescue)
                    {
                        member.RobbyComponent.SetInjuredState(Robby.InjuredState.Injured);
                    }
                    else if (member.RobbyComponent._shoulderTap != null)
                    {
                        member.RobbyComponent._shoulderTap.EnableShoulderTap(false);
                    }
                }
                member.ApplyFullLoadout(sim);
                RefreshFriendlyPointers();
                yield break;
            }
        }
    }

    private static HashSet<int> SnapshotActorIds(VailWorldSimulation sim, VailActorTypeId typeId)
    {
        var ids = new HashSet<int>();
        if (sim._robbyActors != null)
        {
            for (int i = 0; i < sim._robbyActors.Count; i++)
            {
                var ws = sim._robbyActors[i];
                if (ws != null) ids.Add(ws.UniqueId);
            }
        }

        var all = sim.GetAllActors();
        if (all != null)
        {
            for (int i = 0; i < all.Length; i++)
            {
                var ws = all[i];
                if (ws != null && ws.TypeId == typeId) ids.Add(ws.UniqueId);
            }
        }
        return ids;
    }

    private static WorldSimActor FindNewlySpawnedActor(VailWorldSimulation sim, VailActorTypeId typeId, HashSet<int> existingIds)
    {
        if (sim._robbyActors != null)
        {
            for (int i = sim._robbyActors.Count - 1; i >= 0; i--)
            {
                var ws = sim._robbyActors[i];
                if (ws != null && !ws._removed && ws.TypeId == typeId && !existingIds.Contains(ws.UniqueId))
                    return ws;
            }
        }

        var all = sim.GetAllActors();
        if (all != null)
        {
            for (int i = all.Length - 1; i >= 0; i--)
            {
                var ws = all[i];
                if (ws != null && !ws._removed && ws.TypeId == typeId && !existingIds.Contains(ws.UniqueId))
                    return ws;
            }
        }
        return null;
    }

    private static bool TryFindSpawnPoint(Vector3 origin, float minDist, float maxDist, out Vector3 result)
    {
        var terrain = Terrain.activeTerrain;
        for (int attempt = 0; attempt < 16; attempt++)
        {
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float dist = UnityEngine.Random.Range(minDist, maxDist);
            var candidate = new Vector3(
                origin.x + Mathf.Cos(angle) * dist,
                origin.y + 1.4f,
                origin.z + Mathf.Sin(angle) * dist);

            if (!TrySampleGround(candidate, origin.y, terrain, out float groundY))
                continue;

            var pos = new Vector3(candidate.x, groundY + 0.1f, candidate.z);
            if (WaterUtilities.WorldPositionDepthInWater(pos, false) > 0.1f)
                continue;

            result = pos;
            return true;
        }

        result = default;
        return false;
    }

    private static bool TrySampleGround(Vector3 highPoint, float refY, Terrain terrain, out float groundY)
    {
        var hits = Physics.RaycastAll(highPoint, Vector3.down, 25f, ~0, QueryTriggerInteraction.Ignore);
        float bestY = float.MinValue;
        bool found = false;
        float maxSurfaceY = refY + 1.0f;

        if (hits != null)
        {
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (BaseAnchorTracker.IsInvalidSpawnSurfaceHit(h, maxSurfaceY)) continue;
                Vector3 foot = new(highPoint.x, h.point.y, highPoint.z);
                if (!BaseAnchorTracker.HasHeadroom(foot, 1.80f)) continue;
                if (h.point.y > bestY)
                {
                    bestY = h.point.y;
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
            groundY = terrain.SampleHeight(highPoint) + terrain.transform.position.y;
            return Mathf.Abs(groundY - refY) < 25f;
        }

        groundY = refY;
        return false;
    }

    private static CompanionMember FindMemberByUniqueId(int uniqueId)
    {
        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].Record.UniqueId == uniqueId) return Members[i];
        }
        return null;
    }

    private static string PickNextCallsign()
    {
        for (int i = 0; i < Callsigns.Length; i++)
        {
            string candidate = Callsigns[i];
            bool used = false;
            for (int j = 0; j < Members.Count; j++)
            {
                if (Members[j].Record.Callsign == candidate)
                {
                    used = true;
                    break;
                }
            }
            if (!used) return candidate;
        }
        return $"Squad-{Members.Count + 1}";
    }

    private static int PickNextRaceIndex()
    {
        for (int r = 0; r < 8; r++)
        {
            bool used = false;
            for (int j = 0; j < Members.Count; j++)
            {
                if (Members[j].Record.RaceIndex == r)
                {
                    used = true;
                    break;
                }
            }
            if (!used) return r;
        }
        return Members.Count % 8;
    }

    private static List<CompanionRecord> BuildRecordSnapshot()
    {
        var list = new List<CompanionRecord>(Members.Count);
        for (int i = 0; i < Members.Count; i++)
            list.Add(Members[i].Record);
        return list;
    }

    public static string GetStatusSummary()
    {
        if (BoltNetwork.isClient)
        {
            var csb = new StringBuilder($"Client squad ({ClientMirrorRecords.Count}):");
            for (int i = 0; i < ClientMirrorRecords.Count; i++)
            {
                var r = ClientMirrorRecords[i];
                csb.Append($" | {r.Callsign}({SquadRoleInfo.DisplayName(r.Role)}/{SquadRoleInfo.OrderDisplayName(r.Order)})");
            }
            return csb.ToString();
        }

        var sb = new StringBuilder();
        sb.Append($"Squad: {Members.Count}/{SquadConfig.GetMaxCompanions()} | BaseSet={BaseAnchorTracker.HasBase}");
        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            string state = m.Record.IsPendingRescue ? "Injured" : (m.LiveActor != null ? "Active" : "WorldSim");
            sb.Append($" | {m.Record.Callsign}#{m.Record.UniqueId}[{SquadRoleInfo.DisplayName(m.Record.Role)}/{SquadRoleInfo.OrderDisplayName(m.Record.Order)}/{state}]");
        }
        return sb.ToString();
    }

    public static void StartDebugTelemetry(string targetFilter)
    {
        _debugRunId++;
        int runId = _debugRunId;
        RLog.Msg($"[CombatSquad] Starting 10s AI telemetry for '{targetFilter}'...");
        DebugTelemetryRoutine(targetFilter, runId).RunCoro();
    }

    private static IEnumerator DebugTelemetryRoutine(string targetFilter, int runId)
    {
        bool all = string.IsNullOrEmpty(targetFilter) || targetFilter.Equals("all", StringComparison.OrdinalIgnoreCase);

        for (int sec = 0; sec < 10; sec++)
        {
            if (_debugRunId != runId) yield break;

            if (Members.Count == 0)
            {
                RLog.Msg("[CombatSquad][Debug] No active squad soldiers.");
                yield break;
            }

            for (int i = 0; i < Members.Count; i++)
            {
                var m = Members[i];
                if (!all && !string.Equals(m.Record.Callsign, targetFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var a = m.LiveActor;
                if (a == null)
                {
                    RLog.Msg($"[CombatSquad][Debug t+{sec}s] {m.Record.Callsign}: LiveActor=null (WorldSim={m.WorldActor != null})");
                    continue;
                }

                float animSpd = a._animator != null ? a._animator.GetFloat("Speed") : -1f;
                float animDir = a._animator != null ? a._animator.GetFloat("Direction") : -1f;
                Vector3 pos = a.Position();
                float distGoal = m.PathGoal != Vector3.zero ? Vector3.Distance(pos, m.PathGoal) : -1f;
                float distAnchor = m.Record.HasAnchor ? Vector3.Distance(pos, m.AnchorOrCurrentPos(pos)) : -1f;

                RLog.Msg(
                    $"[CombatSquad][Debug t+{sec}s] {m.Record.Callsign} | Role={m.Record.Role} Mode={m.Record.Order} Loc={m.LocomotionState} " +
                    $"ModCtrl={m.IsModControlled} BaseAnchored={m.IsBaseAnchored} CurSpd={m.CurrentAnimSpeed:F2} AnimSpd={animSpd:F2} Dir={animDir:F2} " +
                    $"hasPath={a._hasPath} DistGoal={distGoal:F1} DistAnchor={distAnchor:F1} HasTarget={m.CombatTarget != null}");
            }

            yield return new WaitForSeconds(1.0f);
        }
    }

    public static void InspectRobby()
    {
        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            var pRobby = sim.GetPrefabForActorType(VailActorTypeId.PlayerRobby);
            var robbyPrefab = sim.GetPrefabForActorType(VailActorTypeId.Robby);
            RLog.Msg($"[CombatSquad] Prefabs: PlayerRobby={(pRobby != null ? pRobby.name : "null")}, Robby={(robbyPrefab != null ? robbyPrefab.name : "null")}");
        }

        var active = VailActorManager.GetActiveActors();
        if (active == null) return;

        for (int i = 0; i < active.Length; i++)
        {
            var a = active[i];
            if (a == null || (a.TypeId != VailActorTypeId.Robby && a.TypeId != VailActorTypeId.PlayerRobby)) continue;

            var robby = CompanionMember.FindRobbyComponent(a);
            RLog.Msg($"[CombatSquad] Actor Type={a.TypeId} UID={a.UniqueId} HP={a.GetHealth():F1}/{a.GetMaxHealth():F1} RobbyComp={robby != null} Root={a.transform.root.name}");
        }
    }
}
