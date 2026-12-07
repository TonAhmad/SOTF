using System.Collections;
using System.Text;
using CombatSquad.Config;
using CombatSquad.Data;
using CombatSquad.Network;
using CombatSquad.Roles;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Areas;
using Sons.Gameplay;
using Sons.Physics;
using Sons.Wearable.Armour;
using Sons.Wearable.Clothing;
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
    private static readonly HashSet<int> RecruitedSoldierIds = new();
    private static readonly Dictionary<int, CompanionRecord> ClientRecordById = new();

    private static readonly CompanionMember VanillaKelvinCombatProxy =
        new(new CompanionRecord { UniqueId = -1, Callsign = "Kelvin", Role = SquadRole.Soldier });

    private static float _nextRecruitTime;
    private static bool _needsRestore;
    private static float _restoreStartTime = -1f;
    private static float _nextFriendlyRefreshTime;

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
        _nextRecruitTime = 0f;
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
        if (data?.Members != null)
        {
            for (int i = 0; i < data.Members.Count; i++)
            {
                var r = data.Members[i];
                if (r != null && r.UniqueId != 0)
                {
                    if (r.RaceIndex < 0) r.RaceIndex = i % 8;
                    PendingLoadRecords.Add(r);
                }
            }
        }

        _needsRestore = PendingLoadRecords.Count > 0;
        _restoreStartTime = -1f;
        RLog.Msg($"[CombatSquad] Loaded {PendingLoadRecords.Count} companion record(s) from save.");
    }

    public static SquadSaveData ExportSaveData()
    {
        var data = new SquadSaveData { Version = 2 };
        if (_needsRestore)
        {
            for (int i = 0; i < PendingLoadRecords.Count; i++)
                data.Members.Add(PendingLoadRecords[i]);
            return data;
        }

        for (int i = 0; i < Members.Count; i++)
            data.Members.Add(Members[i].Record);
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

    public static void FastTick(float dt)
    {
        if (BoltNetwork.isClient) return;
        if (Members.Count == 0 && !SquadConfig.IncludeVanillaKelvinInCombat.Value) return;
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

            if (CombatModule.TickDownedRecovery(m, dt))
            {
                continue;
            }

            bool takeControl = RoleBehaviorFactory.Get(m.Record.Role).Tick(m, dt);
            m.SetModControlled(takeControl);
        }

        if (SquadConfig.IncludeVanillaKelvinInCombat.Value)
        {
            TickVanillaKelvinDefense(sim, dt);
        }
        else if (VanillaKelvinCombatProxy.IsModControlled)
        {
            VanillaKelvinCombatProxy.SetModControlled(false);
        }
    }

    public static void SlowTick()
    {
        if (BoltNetwork.isClient) return;
        if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null) return;

        EnsureRobbyPoolCapacity(sim._actorPools);
        WorldCache.RefreshDoorsIfNeeded();
        DoorController.TickAutoCloseGates();

        if (_needsRestore)
        {
            RestorePendingMembers(sim);
            return;
        }

        bool changed = false;
        for (int i = Members.Count - 1; i >= 0; i--)
        {
            var member = Members[i];
            member.TryResolve(sim);

            if (member.IsPermanentlyDead())
            {
                RLog.Msg($"[CombatSquad] Removing fallen soldier {member.Record.Callsign} (UniqueId={member.Record.UniqueId}).");
                member.ReleaseControlPointer();
                member.ClearGpsLocator(sim);
                Members.RemoveAt(i);
                changed = true;
                continue;
            }

            if (member.WorldActor == null && member.MissingSince > 0f && Time.time - member.MissingSince > MissingGraceSeconds)
            {
                RLog.Warning($"[CombatSquad] Soldier {member.Record.Callsign} missing > {MissingGraceSeconds}s; pruning record.");
                member.ReleaseControlPointer();
                Members.RemoveAt(i);
                changed = true;
            }
        }

        if (changed)
        {
            RefreshRecruitedSoldierIds();
            BroadcastCurrentSquad();
        }
    }

    private static void TickVanillaKelvinDefense(VailWorldSimulation sim, float dt)
    {
        var kelvinWs = sim.FindRobbyActor();
        if (kelvinWs == null) return;
        var kelvinActor = VailActorManager.FindActiveActor(kelvinWs);
        if (kelvinActor == null || kelvinActor.IsDead() || kelvinActor.IsDying()) return;

        if (VanillaKelvinCombatProxy.LiveActor == null || VanillaKelvinCombatProxy.LiveActor.Pointer != kelvinActor.Pointer)
        {
            VanillaKelvinCombatProxy.WorldActor = kelvinWs;
            VanillaKelvinCombatProxy.TryResolve(sim);
        }

        var enemy = CombatModule.AcquireTarget(VanillaKelvinCombatProxy, kelvinActor.Position(), 16f, includeAnimals: false);
        if (enemy != null)
        {
            VanillaKelvinCombatProxy.SetModControlled(true);
            CombatModule.TickRangedCombat(VanillaKelvinCombatProxy, enemy, dt);
        }
        else
        {
            VanillaKelvinCombatProxy.SetModControlled(false);
        }
    }

    private static void RefreshFriendlyPointers()
    {
        FriendlyActorPointers.Clear();
        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].LiveActor != null)
            {
                FriendlyActorPointers.Add(Members[i].LiveActor.Pointer);
            }
        }
    }

    private static void RestorePendingMembers(VailWorldSimulation sim)
    {
        if (_restoreStartTime < 0f) _restoreStartTime = Time.time;

        for (int i = PendingLoadRecords.Count - 1; i >= 0; i--)
        {
            var rec = PendingLoadRecords[i];
            var ws = sim.FindWorldActor(rec.UniqueId);
            if (ws != null && !ws._removed)
            {
                ws._alwaysRelevant = true;
                var member = new CompanionMember(rec, ws);
                Members.Add(member);
                member.TryResolve(sim);
                PendingLoadRecords.RemoveAt(i);
                FinalizeRestoredState(member).RunCoro();
            }
        }
        RefreshRecruitedSoldierIds();

        if (PendingLoadRecords.Count == 0 || Time.time - _restoreStartTime > MissingGraceSeconds)
        {
            if (PendingLoadRecords.Count > 0)
            {
                RLog.Warning($"[CombatSquad] Dropped {PendingLoadRecords.Count} unresolved record(s) after load timeout.");
                PendingLoadRecords.Clear();
            }
            _needsRestore = false;
            BroadcastCurrentSquad();
        }
    }

    public static void HandleRecruitRequest(
        Vector3 origin,
        ulong requesterPlayerId,
        bool instant,
        bool bypassCooldown,
        SquadRole initialRole = SquadRole.Soldier)
    {
        if (BoltNetwork.isClient) return;

        if (!VailWorldSimulation.TryGetInstance(out var sim) || sim == null)
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, "World simulation not ready.");
            return;
        }

        EnsureRobbyPoolCapacity(sim._actorPools);
        WorldCache.RefreshDoorsIfNeeded();
        DoorController.TickAutoCloseGates();

        int maxCompanions = SquadConfig.GetMaxCompanions();
        if (Members.Count >= maxCompanions)
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, $"Squad is full ({Members.Count}/{maxCompanions}).");
            return;
        }

        if (!bypassCooldown && Time.time < _nextRecruitTime)
        {
            int remaining = Mathf.CeilToInt(_nextRecruitTime - Time.time);
            SquadNet.Event.SendFeedback(requesterPlayerId, $"Flare signal cooling down ({remaining}s).");
            return;
        }

        if (!TryFindSpawnPoint(origin, instant ? 4f : 10f, instant ? 7f : 18f, out var spawnPos))
        {
            SquadNet.Event.SendFeedback(requesterPlayerId, "No dry ground nearby for a soldier spawn.");
            return;
        }

        bool useSoldierPrefab = SquadConfig.UseSoldierBody.Value &&
                                sim.GetPrefabForActorType(VailActorTypeId.PlayerRobby) != null;
        var spawnType = useSoldierPrefab ? VailActorTypeId.PlayerRobby : VailActorTypeId.Robby;

        var existingIds = SnapshotActorIds(sim, spawnType);
        var toOrigin = origin - spawnPos;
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
            SquadNet.Event.SendFeedback(requesterPlayerId, "No soldier responded to the signal.");
            return;
        }

        spawnedWs._alwaysRelevant = true;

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
            Order = SquadOrder.Auto,
            Weapon = WeaponStyle.RoleDefault,
            IsPendingRescue = !instant,
            IsPlayerModel = useSoldierPrefab
        };

        var member = new CompanionMember(record, spawnedWs);
        Members.Add(member);
        RefreshRecruitedSoldierIds();

        if (!bypassCooldown)
        {
            _nextRecruitTime = Time.time + SquadConfig.GetRecruitCooldown();
        }

        FinalizeSpawnedMember(member, instant).RunCoro();
        BroadcastCurrentSquad();

        string roleName = SquadRoleInfo.DisplayName(initialRole);
        string msg = instant
            ? $"{callsign} ({roleName}) joined your squad ({Members.Count}/{maxCompanions})."
            : $"Flare answered — injured {roleName} ({callsign}) spotted nearby!";
        SquadNet.Event.SendFeedback(requesterPlayerId, msg);
        RLog.Msg($"[CombatSquad] Spawned {callsign} ({spawnType}, Role={roleName}, UniqueId={record.UniqueId}) at {spawnPos}.");
    }

    public static void OnRobbyHelpedUp(Robby robby, Transform helpingPlayer)
    {
        if (BoltNetwork.isClient || robby == null || robby._actor == null) return;

        int uid = robby._actor.UniqueId;
        var member = FindMemberByUniqueId(uid);
        if (member == null || !member.Record.IsPendingRescue) return;

        member.Record.IsPendingRescue = false;
        RefreshRecruitedSoldierIds();
        if (robby._shoulderTap != null) robby._shoulderTap.EnableShoulderTap(false);

        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            member.ApplyFullLoadout(sim);
        }

        BroadcastCurrentSquad();

        int max = SquadConfig.GetMaxCompanions();
        string msg = $"{member.Record.Callsign} rescued and ready ({Members.Count}/{max})!";
        SquadNet.ShowLocalHudMessage(msg);

        if (BoltNetwork.isServer && helpingPlayer != null)
        {
            var e = helpingPlayer.GetComponent<BoltEntity>();
            if (e != null && e.isAttached && e.networkId.PackedValue != SquadNet.Me)
            {
                SquadNet.Event.SendFeedback(e.networkId.PackedValue, msg);
            }
        }
    }

    public static void SetMemberRole(int uniqueId, SquadRole role, Vector3 anchorPos, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        m.Record.Role = role;
        m.Record.Order = SquadOrder.Auto;
        m.CombatTarget = null;
        m.HasWorkSubGoal = false;
        m.IsHoldingAtGoal = false;
        m.CarriedItemId = 0;

        if (role == SquadRole.Builder || role == SquadRole.Cook || role == SquadRole.Gatherer || role == SquadRole.Guard)
        {
            m.SetAnchor(anchorPos);
        }
        else
        {
            m.Record.HasAnchor = false;
        }

        m.SetModControlled(false);
        m.InvalidateLoadout();
        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            m.ApplyFullLoadout(sim);
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} assigned role: {SquadRoleInfo.DisplayName(role)}.");
    }

    public static void SetMemberOrder(int uniqueId, SquadOrder order, Vector3 anchorPos, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        m.Record.Order = order;
        m.CombatTarget = null;
        m.HasWorkSubGoal = false;
        m.IsHoldingAtGoal = false;

        if (order == SquadOrder.GuardHere)
        {
            m.SetAnchor(anchorPos);
        }
        else if (order == SquadOrder.Follow || order == SquadOrder.Auto)
        {
            m.Record.HasAnchor = false;
        }

        if (order == SquadOrder.Passive || order == SquadOrder.Auto)
        {
            m.SetModControlled(false);
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} order: {SquadRoleInfo.OrderDisplayName(order)}.");
    }

    public static void SetMemberWeapon(int uniqueId, WeaponStyle weapon, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;
        var m = FindMemberByUniqueId(uniqueId);
        if (m == null) return;

        m.Record.Weapon = weapon;
        m.InvalidateLoadout();
        if (VailWorldSimulation.TryGetInstance(out var sim) && sim != null)
        {
            m.ApplyFullLoadout(sim);
        }

        BroadcastCurrentSquad();
        SquadNet.Event.SendFeedback(requesterId, $"{m.Record.Callsign} equipped: {SquadRoleInfo.WeaponDisplayName(weapon)}.");
    }

    public static void ExecuteSquadOrder(SquadOrder order, Vector3 leaderPos, bool rallyNow, ulong requesterId)
    {
        if (BoltNetwork.isClient) return;

        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            if (m.Record.IsPendingRescue) continue;

            m.Record.Order = order;
            m.CombatTarget = null;
            m.HasWorkSubGoal = false;
            m.IsHoldingAtGoal = false;

            if (order == SquadOrder.GuardHere)
            {
                float angle = i * (Mathf.PI * 2f / System.Math.Max(1, Members.Count));
                Vector3 post = leaderPos + new Vector3(Mathf.Cos(angle) * 3f, 0f, Mathf.Sin(angle) * 3f);
                m.SetAnchor(post);
            }
            else if (order == SquadOrder.Follow || order == SquadOrder.Auto)
            {
                m.Record.HasAnchor = false;
            }

            if (rallyNow && m.LiveActor != null && !m.LiveActor.IsDead())
            {
                CombatModule.CheckCatchUpTeleport(m, leaderPos, 35f);
            }
        }

        BroadcastCurrentSquad();
        string label = rallyNow ? "Squad rallying to your position!" : $"All soldiers: {SquadRoleInfo.OrderDisplayName(order)}.";
        SquadNet.Event.SendFeedback(requesterId, label);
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
                origin.y + 15f,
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
        var hits = Physics.RaycastAll(highPoint, Vector3.down, 45f, ~0, QueryTriggerInteraction.Ignore);
        float bestY = float.MinValue;
        bool found = false;

        if (hits != null)
        {
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.collider.isTrigger) continue;
                if (h.collider.GetComponentInParent<VailActor>() != null) continue;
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
        sb.Append($"Squad: {Members.Count}/{SquadConfig.GetMaxCompanions()}");
        for (int i = 0; i < Members.Count; i++)
        {
            var m = Members[i];
            string state = m.Record.IsPendingRescue ? "Injured" : (m.LiveActor != null ? "Active" : "WorldSim");
            sb.Append($" | {m.Record.Callsign}#{m.Record.UniqueId}[{SquadRoleInfo.DisplayName(m.Record.Role)}/{SquadRoleInfo.OrderDisplayName(m.Record.Order)}/{state}]");
        }
        return sb.ToString();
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

            var clothSys = a.GetComponentInChildren<PlayerClothingSystem>(true);
            if (clothSys != null && clothSys._allClothing != null)
            {
                RLog.Msg($"[CombatSquad]   Clothing options={clothSys._allClothing.Count}");
            }

            var armourSys = a.GetComponentInChildren<PlayerArmourSystem>(true);
            if (armourSys != null && armourSys._armourPieces != null)
            {
                RLog.Msg($"[CombatSquad]   Armour pieces={armourSys._armourPieces.Count}, slots={(armourSys.GetSlotOrder() != null ? armourSys.GetSlotOrder().Count : 0)}");
                for (int p = 0; p < armourSys._armourPieces.Count; p++)
                {
                    var piece = armourSys._armourPieces[p];
                    RLog.Msg($"    Armour[{p}]: itemId={piece?._itemId}, hasRenderable={piece?._renderable != null}");
                }
            }
        }
    }
}
