using CombatSquad.Config;
using CombatSquad.Data;
using CombatSquad.Network;
using Pathfinding;
using Sons.Ai.Vail;
using Sons.Gameplay;
using SonsSdk;
using UnityEngine;

namespace CombatSquad.Core;

public enum SoldierLocomotionState
{
    IdleAtPost,
    WalkingToGoal,
    JoggingToThreat,
    EngagingRanged,
    WorkingAtStation
}

public sealed class CompanionMember
{
    private const float ReacquireInterval = 1.0f;

    private float _nextResolveTime;
    private bool _loadoutApplied;

    public CompanionRecord Record { get; }
    public WorldSimActor WorldActor { get; set; }
    public VailActor LiveActor { get; private set; }
    public Robby RobbyComponent { get; private set; }
    public float MissingSince { get; set; } = -1f;

    // Runtime AI / Combat / Navigation state (host-only, not serialized)
    public bool IsModControlled { get; private set; }
    public IntPtr LastControlledPointer { get; private set; }
    public VailActor CombatTarget { get; set; }
    public float NextEnemyScanTime { get; set; }
    public float NextAttackTime { get; set; }

    // Frame-rate locomotion & cached post state
    public SoldierLocomotionState LocomotionState { get; set; } = SoldierLocomotionState.IdleAtPost;
    public float TargetAnimSpeed { get; set; }
    public float CurrentAnimSpeed { get; set; }
    public Quaternion DesiredRotation { get; set; } = Quaternion.identity;
    public bool HasDesiredRotation { get; set; }
    public bool HasCachedPost { get; set; }
    public Vector3 CachedPostAnchor { get; set; }
    public Vector3 CachedPostSpot { get; set; }

    // A* NavMesh pathfinding
    public ABPath PendingPath { get; set; }
    public List<Vector3> PathWaypoints { get; } = new();
    public int PathWaypointIndex { get; set; }
    public Vector3 PathGoal { get; set; }
    public float NextRepathTime { get; set; }
    public Vector3 StuckCheckPos { get; set; }
    public float StuckCheckTime { get; set; }
    public int StuckStrikes { get; set; }
    public float DetourUntil { get; set; }
    public int DetourSign { get; set; } = 1;

    // Doors, tools & ranged aim
    public float PushDoorUntil { get; set; }
    public float NextDoorProbeTime { get; set; }
    public int EquippedHandItemId { get; set; }
    public float NextToolSwapTime { get; set; }
    public float AimPoseUntil { get; set; }

    // Calm AI / base-stay hysteresis & kiting
    public bool IsHoldingAtGoal { get; set; }
    public Vector3 LastHoldGoal { get; set; }
    public float NextKiteTime { get; set; }
    public Vector3 KiteDestination { get; set; }
    public float KiteUntil { get; set; }

    // Builder / recovery timers & multi-floor stair tracking
    public float RoleWorkTimer { get; set; }
    public float DownedTimer { get; set; }
    public int ActiveBlueprintId { get; set; }
    public int BlueprintFailStrikes { get; set; }
    public int ActiveStairsId { get; set; }
    public int StairPhase { get; set; }
    public float StairStartedAt { get; set; }
    public float StairCooldownUntil { get; set; }
    public string LastBuilderLogKey { get; set; } = string.Empty;
    public float BlueprintBestDist { get; set; } = float.MaxValue;
    public float BlueprintLastProgressTime { get; set; }
    public float NextBuilderWarpTime { get; set; }
    public bool LoggedFirstBlueprintAdd { get; set; }

    public bool IsBaseAnchored =>
        Record.Role == SquadRole.Builder ||
        Record.Order == SquadOrder.StayAtBase;

    public bool IsInvulnerableBuilder =>
        Record.Role == SquadRole.Builder &&
        !Record.IsPendingRescue;

    public CompanionMember(CompanionRecord record, WorldSimActor worldActor = null)
    {
        Record = record;
        WorldActor = worldActor;
    }

    public Vector3 AnchorOrCurrentPos(Vector3 fallback)
    {
        if (Record.HasAnchor) return new Vector3(Record.AnchorX, Record.AnchorY, Record.AnchorZ);
        if (BaseAnchorTracker.HasBase) return BaseAnchorTracker.BasePosition;
        if (LiveActor != null) return LiveActor.Position();
        if (WorldActor != null) return WorldActor._position;
        return fallback;
    }

    public void SetAnchor(Vector3 pos)
    {
        Record.HasAnchor = true;
        Record.AnchorX = pos.x;
        Record.AnchorY = pos.y;
        Record.AnchorZ = pos.z;
        HasCachedPost = false;
        IsHoldingAtGoal = false;
    }

    public void ClearNavPath()
    {
        PendingPath = null;
        PathWaypoints.Clear();
        PathWaypointIndex = 0;
        StuckStrikes = 0;
        StuckCheckTime = 0f;
        KiteUntil = 0f;
        ActiveStairsId = 0;
        StairPhase = 0;
        StairStartedAt = 0f;
    }

    public void EnsureHandItem(int itemId, bool urgent = false)
    {
        if (LiveActor == null || itemId <= 0) return;
        if (itemId == EquippedHandItemId) return;
        if (!urgent && Time.time < NextToolSwapTime) return;

        EquippedHandItemId = itemId;
        NextToolSwapTime = Time.time + 1.5f;
        SoldierAppearance.AttachItemProp(LiveActor, RobbyComponent, itemId);
        SquadNet.Event.BroadcastHandItem(Record.UniqueId, itemId);
    }

    public bool TryResolve(VailWorldSimulation sim)
    {
        if (sim == null) return false;

        if (LiveActor != null && !LiveActor.IsDead())
        {
            if (WorldActor == null) WorldActor = LiveActor.GetWorldSimActor();
            if (WorldActor != null) WorldActor._alwaysRelevant = true;
            if (RobbyComponent == null) RobbyComponent = FindRobbyComponent(LiveActor);
            if (!_loadoutApplied) ApplyFullLoadout(sim);
            MissingSince = -1f;
            return true;
        }

        if (Time.time < _nextResolveTime) return false;
        _nextResolveTime = Time.time + ReacquireInterval;

        if (WorldActor == null || WorldActor._removed)
        {
            WorldActor = sim.FindWorldActor(Record.UniqueId);
        }

        if (WorldActor == null || WorldActor._removed)
        {
            ReleaseControlPointer();
            LiveActor = null;
            RobbyComponent = null;
            if (MissingSince < 0f) MissingSince = Time.time;
            return false;
        }

        MissingSince = -1f;
        WorldActor._alwaysRelevant = true;

        var active = VailActorManager.FindActiveActor(WorldActor);
        if (active != null)
        {
            LiveActor = active;
            RobbyComponent = FindRobbyComponent(active);
            _loadoutApplied = false;
            ApplyFullLoadout(sim);
            return true;
        }

        ReleaseControlPointer();
        LiveActor = null;
        RobbyComponent = null;
        return false;
    }

    public void ApplyFullLoadout(VailWorldSimulation sim)
    {
        if (WorldActor != null)
        {
            WorldActor._alwaysRelevant = true;
            if (sim != null)
            {
                bool showGps = Record.IsPendingRescue
                    ? SquadConfig.ShowUnrecruitedCampMarkers.Value
                    : SquadConfig.EnableGpsMarkers.Value;
                sim.SetActorGpsLocator(WorldActor, showGps, 0);
            }
        }

        if (LiveActor == null) return;

        int itemId = Record.Role == SquadRole.Builder
            ? ItemTools.Identifiers.RepairTool
            : SquadRoleInfo.GetWeaponSpec(Record.Weapon, Record.Role).ItemId;

        EquippedHandItemId = itemId;
        SoldierAppearance.ApplySoldierLoadout(LiveActor, RobbyComponent, Record, itemId);
        SquadNet.Event.BroadcastHandItem(Record.UniqueId, itemId);
        _loadoutApplied = true;
    }

    public void InvalidateLoadout() => _loadoutApplied = false;

    public void SetModControlled(bool active)
    {
        if (LiveActor == null)
        {
            ReleaseControlPointer();
            return;
        }

        if (active == IsModControlled && LastControlledPointer == LiveActor.Pointer) return;

        IsModControlled = active;
        if (active)
        {
            LastControlledPointer = LiveActor.Pointer;
            SquadManager.SetControlledPointer(LastControlledPointer, true);

            try
            {
                LiveActor.InterruptCurrentAction(InterruptReason.Unknown);
                LiveActor.ClearActiveAction();
                LiveActor.ClearPath();
                LiveActor.HoldAtTarget();
                LiveActor.SetCurrentState(Sons.Ai.Vail.State.World, false);
            }
            catch
            {
            }

            TargetAnimSpeed = 0f;
            CurrentAnimSpeed = 0f;
            LocomotionState = SoldierLocomotionState.IdleAtPost;
            ZeroAllActionAnimatorParams(LiveActor._animator);
        }
        else
        {
            ReleaseControlPointer();
            ClearNavPath();
            IsHoldingAtGoal = false;
            TargetAnimSpeed = 0f;
            CurrentAnimSpeed = 0f;
            LocomotionState = SoldierLocomotionState.IdleAtPost;
            ZeroAllActionAnimatorParams(LiveActor._animator);
        }
    }

    public void EnforceNativeSilence()
    {
        if (LiveActor == null || LiveActor.IsDead()) return;

        try
        {
            if (LiveActor._hasPath || LiveActor._hasMoveToTarget)
            {
                LiveActor.ClearPath();
                LiveActor.HoldAtTarget();
            }
        }
        catch
        {
        }
    }

    private static void ZeroAllActionAnimatorParams(Animator anim)
    {
        if (anim == null) return;
        anim.SetBool("Hide", false);
        anim.SetBool("Cower", false);
        anim.SetBool("BackAway", false);
        anim.SetBool("Attack", false);
        anim.SetBool("PointAtEnemies", false);
        anim.SetBool("PushDoor", false);
        anim.SetBool("Repair", false);
        anim.SetBool("BuildFire", false);
        anim.SetBool("ClearBrush", false);
        anim.SetBool("CatchFish", false);
        anim.SetBool("Emote", false);
        anim.SetFloat("Speed", 0f);
        anim.SetFloat("Direction", 0f);
    }

    public void ReleaseControlPointer()
    {
        IsModControlled = false;
        if (LastControlledPointer != IntPtr.Zero)
        {
            SquadManager.SetControlledPointer(LastControlledPointer, false);
            LastControlledPointer = IntPtr.Zero;
        }
    }

    public bool IsPermanentlyDead() => LiveActor != null && LiveActor.IsDead();

    public void ClearGpsLocator(VailWorldSimulation sim)
    {
        if (sim != null && WorldActor != null && !WorldActor._removed)
        {
            sim.SetActorGpsLocator(WorldActor, false, 0);
        }
    }

    public static Robby FindRobbyComponent(VailActor actor)
    {
        if (actor == null) return null;
        return actor.GetComponent<Robby>()
            ?? actor.GetComponentInChildren<Robby>(true)
            ?? actor.GetComponentInParent<Robby>()
            ?? (actor.transform.root != null ? actor.transform.root.GetComponentInChildren<Robby>(true) : null);
    }
}
