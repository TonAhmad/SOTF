using CombatSquad.Config;
using Construction;
using Pathfinding;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Core;

public static class NavigationModule
{
    public const float ArriveRadiusAnchor = 1.6f;
    public const float ArriveRadiusFollow = 3.0f;
    public const float ResumeRadiusFollow = 6.0f;
    public const float ResumeRadiusAnchor = 3.2f;
    public const float AnchoredLeashRadius = 16.0f;

    private const float WaypointReachDist = 1.25f;
    private const float RepathInterval = 1.25f;
    private const float RepathGoalShiftSqr = 6.25f;
    private const float StuckCheckInterval = 1.8f;
    private const float StuckMoveThreshold = 0.45f;
    private const float SeparationRadius = 1.65f;
    private const float SpeedDampRate = 4.0f;
    private const float SpeedSnapEpsilon = 0.02f;

    private static bool _layerMaskReady;
    private static int _excludedLayersMask;

    public static void StopAtPost(CompanionMember member, Vector3? facePosition = null)
    {
        if (member == null) return;

        member.LocomotionState = SoldierLocomotionState.IdleAtPost;
        member.TargetAnimSpeed = 0f;
        member.IsHoldingAtGoal = true;
        member.PushDoorUntil = 0f;
        member.ClearNavPath();

        if (facePosition.HasValue && member.LiveActor != null)
        {
            Vector3 flat = facePosition.Value - member.LiveActor.Position();
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.01f)
            {
                member.DesiredRotation = Quaternion.LookRotation(flat.normalized);
                member.HasDesiredRotation = true;
            }
        }
    }

    public static void TickFrameLocomotion(CompanionMember member, float dt)
    {
        var actor = member?.LiveActor;
        if (actor == null || actor.IsDead()) return;

        member.CurrentAnimSpeed = Mathf.MoveTowards(member.CurrentAnimSpeed, member.TargetAnimSpeed, dt * SpeedDampRate);
        if (member.TargetAnimSpeed <= 0f && member.CurrentAnimSpeed < SpeedSnapEpsilon)
        {
            member.CurrentAnimSpeed = 0f;
        }

        if (member.HasDesiredRotation)
        {
            actor._goalRotation = member.DesiredRotation;
            actor.transform.rotation = Quaternion.RotateTowards(actor.transform.rotation, member.DesiredRotation, dt * 360f);
        }

        var anim = actor._animator;
        if (anim == null) return;

        anim.SetFloat("Speed", member.CurrentAnimSpeed);
        anim.SetFloat("Direction", 0f);
        anim.SetBool("Hide", false);
        anim.SetBool("Cower", false);
        anim.SetBool("BackAway", false);
        anim.SetBool("Attack", false);
        anim.SetBool("PushDoor", Time.time < member.PushDoorUntil && member.CurrentAnimSpeed > 0.04f);

        if (member.LocomotionState != SoldierLocomotionState.EngagingRanged && Time.time >= member.AimPoseUntil)
        {
            anim.SetBool("PointAtEnemies", false);
        }
    }

    public static bool NavigateToward(
        CompanionMember member,
        Vector3 destination,
        float stopDist,
        bool run,
        float dt,
        float hysteresisPadding = ResumeRadiusAnchor,
        float maxAnchorRadius = AnchoredLeashRadius,
        bool allowStuckGiveUp = true)
    {
        var actor = member?.LiveActor;
        if (actor == null) return false;

        Vector3 pos = actor.Position();

        // Clamp anchored soldiers & builders inside their configured horizontal base radius
        if (member.IsBaseAnchored)
        {
            Vector3 anchor = member.AnchorOrCurrentPos(pos);
            Vector3 fromAnchor = destination - anchor;
            fromAnchor.y = 0f;
            if (fromAnchor.magnitude > maxAnchorRadius)
            {
                Vector3 clamped = anchor + fromAnchor.normalized * maxAnchorRadius;
                clamped.y = destination.y;
                destination = clamped;
            }
        }

        // If goal shifted significantly while we were parked at a previous spot, wake up cleanly
        if (member.IsHoldingAtGoal && Vector3.SqrMagnitude(destination - member.LastHoldGoal) > 2.25f)
        {
            member.IsHoldingAtGoal = false;
            member.ClearNavPath();
        }

        Vector3 toGoal = destination - pos;
        Vector3 flatToGoal = new(toGoal.x, 0f, toGoal.z);
        float goalDist = flatToGoal.magnitude;
        float dy = destination.y - pos.y;

        RampStructure connectingRamp = Mathf.Abs(dy) > 2.0f && Time.time >= member.StairCooldownUntil
            ? WorldCache.FindConnectingRamp(pos, destination, 30f)
            : null;
        bool sameFloorEnough = Mathf.Abs(dy) <= 2.0f || connectingRamp == null;

        if (sameFloorEnough && member.IsHoldingAtGoal)
        {
            if (goalDist <= stopDist + hysteresisPadding)
            {
                EnterHoldState(member, destination);
                return true;
            }
            member.IsHoldingAtGoal = false;
        }

        if (sameFloorEnough && goalDist <= stopDist)
        {
            EnterHoldState(member, destination);
            return true;
        }

        // Handle multi-floor stair climbing if destination is on another floor and stairs exist
        Vector3 activeDestination = destination;
        bool useNavMesh = !IsAboveTerrain(pos, 1.35f);

        if (TrySteerViaStairs(member, pos, destination, connectingRamp, ref activeDestination, ref useNavMesh))
        {
            // Stair route active; update flat vector to stair target
            toGoal = activeDestination - pos;
            flatToGoal = new Vector3(toGoal.x, 0f, toGoal.z);
        }
        else if (useNavMesh)
        {
            PollPendingPath(member, pos);
            RequestPathIfNeeded(member, actor, pos, activeDestination);

            if (sameFloorEnough &&
                member.PathWaypoints.Count > 0 &&
                member.PathWaypointIndex >= member.PathWaypoints.Count &&
                goalDist <= stopDist + 2.0f)
            {
                EnterHoldState(member, destination);
                return true;
            }
        }
        else
        {
            member.PendingPath = null;
            member.PathWaypoints.Clear();
        }

        Vector3 steerTarget = useNavMesh
            ? PickCurrentWaypoint(member, pos, activeDestination)
            : activeDestination;

        Vector3 toWaypoint = steerTarget - pos;
        Vector3 flatDir = new(toWaypoint.x, 0f, toWaypoint.z);
        if (flatDir.sqrMagnitude < 0.01f)
        {
            flatDir = flatToGoal;
        }

        Vector3 desiredDir = flatDir.sqrMagnitude > 0.001f ? flatDir.normalized : actor.transform.forward;
        bool allowOuterGates = !member.IsBaseAnchored;

        DoorController.TryOpenNearbyDoors(member, desiredDir, widerSearch: false, allowOuterGates: allowOuterGates);

        Vector3 sep = member.StairPhase > 0 ? Vector3.zero : ComputeSquadSeparation(member, pos);
        Vector3 combinedDir = desiredDir + sep * 0.30f;
        combinedDir.y = 0f;
        if (combinedDir.sqrMagnitude < 0.001f) combinedDir = desiredDir;
        combinedDir.Normalize();

        if (!HandleStuckRecovery(member, actor, pos, goalDist, stopDist, sameFloorEnough, desiredDir, run, allowOuterGates, allowStuckGiveUp))
        {
            return true;
        }

        if (Time.time < member.DetourUntil && member.StairPhase == 0)
        {
            float detourAngle = (member.StuckStrikes % 2 == 0) ? 105f : 70f;
            combinedDir = Quaternion.Euler(0f, detourAngle * member.DetourSign, 0f) * combinedDir;
            combinedDir.y = 0f;
            if (combinedDir.sqrMagnitude > 0.001f) combinedDir.Normalize();
        }

        member.LocomotionState = run ? SoldierLocomotionState.JoggingToThreat : SoldierLocomotionState.WalkingToGoal;
        member.TargetAnimSpeed = run ? SquadConfig.GetJogAnimSpeed() : SquadConfig.GetWalkAnimSpeed();
        member.DesiredRotation = Quaternion.LookRotation(combinedDir);
        member.HasDesiredRotation = true;
        return false;
    }

    private static bool TrySteerViaStairs(
        CompanionMember member,
        Vector3 pos,
        Vector3 finalDestination,
        RampStructure connectingRamp,
        ref Vector3 outTarget,
        ref bool useNavMesh)
    {
        float dy = finalDestination.y - pos.y;
        if (Mathf.Abs(dy) <= 2.0f || Time.time < member.StairCooldownUntil)
        {
            member.ActiveStairsId = 0;
            member.StairPhase = 0;
            member.StairStartedAt = 0f;
            return false;
        }

        if (connectingRamp == null)
        {
            if (member.ActiveStairsId == 0) return false;
            // If we were already mid-stairs, keep finishing the climb
            connectingRamp = FindRampById(member.ActiveStairsId);
            if (connectingRamp == null)
            {
                member.ActiveStairsId = 0;
                member.StairPhase = 0;
                member.StairStartedAt = 0f;
                return false;
            }
        }

        if (member.StairStartedAt > 0f && Time.time - member.StairStartedAt > 9.0f)
        {
            member.ActiveStairsId = 0;
            member.StairPhase = 0;
            member.StairStartedAt = 0f;
            member.StairCooldownUntil = Time.time + 8.0f;
            return false;
        }

        connectingRamp.CalcRampPositions(out Vector3 highPos, out Vector3 lowPos, out Vector3 midPos);
        if (lowPos.y > highPos.y)
        {
            (highPos, lowPos) = (lowPos, highPos);
        }

        Vector3 rampFlat = highPos - lowPos;
        rampFlat.y = 0f;
        if (rampFlat.sqrMagnitude < 0.01f)
        {
            member.ActiveStairsId = 0;
            member.StairPhase = 0;
            member.StairStartedAt = 0f;
            return false;
        }

        Vector3 rampDir = rampFlat.normalized;
        bool goingUp = dy > 0f;
        Vector3 entry = goingUp ? (lowPos - rampDir * 1.15f) : (highPos + rampDir * 1.15f);
        Vector3 exit = goingUp ? (highPos + rampDir * 1.15f) : (lowPos - rampDir * 1.15f);
        entry.y = goingUp ? lowPos.y : highPos.y;
        exit.y = goingUp ? highPos.y : lowPos.y;

        int rampId = connectingRamp.GetInstanceID();
        if (member.ActiveStairsId != rampId)
        {
            member.ActiveStairsId = rampId;
            member.StairPhase = 1;
            member.StairStartedAt = Time.time;
        }

        if (member.StairPhase == 1)
        {
            if (FlatDistSqr(pos, entry) <= 1.75f * 1.75f)
            {
                member.StairPhase = 2;
            }
            else
            {
                outTarget = entry;
                return true;
            }
        }

        if (member.StairPhase == 2)
        {
            useNavMesh = false;
            if (FlatDistSqr(pos, exit) <= 1.45f * 1.45f || Mathf.Abs(finalDestination.y - pos.y) <= 1.25f)
            {
                member.ActiveStairsId = 0;
                member.StairPhase = 0;
                member.StairStartedAt = 0f;
                return false;
            }

            // Walk through midPos first if still more than 2m from midPos, otherwise straight to exit landing
            outTarget = FlatDistSqr(pos, midPos) > 1.8f * 1.8f && FlatDistSqr(pos, exit) > FlatDistSqr(midPos, exit)
                ? midPos
                : exit;
            return true;
        }

        return false;
    }

    private static RampStructure FindRampById(int id)
    {
        for (int i = 0; i < WorldCache.Ramps.Count; i++)
        {
            var r = WorldCache.Ramps[i];
            if (r != null && r.GetInstanceID() == id) return r;
        }
        return null;
    }

    private static bool IsAboveTerrain(Vector3 pos, float minHeightAboveTerrain)
    {
        var t = Terrain.activeTerrain;
        if (t == null) return false;
        float terrainY = t.SampleHeight(pos) + t.transform.position.y;
        return pos.y - terrainY > minHeightAboveTerrain;
    }

    private static float FlatDistSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    public static bool IsPlayerCollider(Collider col)
    {
        if (col == null) return false;
        if (LocalPlayer.Transform != null && col.transform.IsChildOf(LocalPlayer.Transform)) return true;

        var players = PlayerTracker.Instance?.AllPlayers;
        if (players != null)
        {
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p != null && col.transform.IsChildOf(p.transform)) return true;
            }
        }
        return false;
    }

    public static int GetExcludedObstacleLayerMask()
    {
        if (_layerMaskReady) return _excludedLayersMask;
        _layerMaskReady = true;

        int excluded = 0;
        string[] ignoreNames = { "Foliage", "Bush", "Grass", "Water", "Ignore Raycast" };
        for (int i = 0; i < ignoreNames.Length; i++)
        {
            int layer = LayerMask.NameToLayer(ignoreNames[i]);
            if (layer >= 0)
            {
                excluded |= 1 << layer;
            }
        }

        _excludedLayersMask = excluded;
        return _excludedLayersMask;
    }

    private static void EnterHoldState(CompanionMember member, Vector3 destination)
    {
        member.LocomotionState = SoldierLocomotionState.IdleAtPost;
        member.TargetAnimSpeed = 0f;
        member.IsHoldingAtGoal = true;
        member.LastHoldGoal = destination;
        member.PushDoorUntil = 0f;
        member.ClearNavPath();
    }

    private static void PollPendingPath(CompanionMember member, Vector3 pos)
    {
        var pending = member.PendingPath;
        if (pending == null || !pending.IsDone()) return;

        member.PendingPath = null;

        if ((pending.CompleteState == PathCompleteState.Complete || pending.CompleteState == PathCompleteState.Partial) &&
            pending.vectorPath != null &&
            pending.vectorPath.Count > 0)
        {
            member.PathWaypoints.Clear();
            member.PathWaypointIndex = 0;

            if (pending.vectorPath.Count == 1 && FlatDistSqr(pending.vectorPath[0], pos) <= 2.25f)
            {
                return;
            }

            int count = pending.vectorPath.Count;
            for (int i = 0; i < count; i++)
            {
                member.PathWaypoints.Add(pending.vectorPath[i]);
            }

            AdvanceReachedWaypoints(member, pos);
        }
    }

    private static void RequestPathIfNeeded(CompanionMember member, VailActor actor, Vector3 pos, Vector3 destination)
    {
        if (AstarPath.active == null || member.PendingPath != null) return;

        bool goalShifted = (destination - member.PathGoal).sqrMagnitude > RepathGoalShiftSqr;
        bool needNewPath = member.PathWaypoints.Count == 0 || member.PathWaypointIndex >= member.PathWaypoints.Count;

        if (Time.time < member.NextRepathTime && !goalShifted && !needNewPath) return;

        member.NextRepathTime = Time.time + RepathInterval;
        member.PathGoal = destination;

        try
        {
            var path = ABPath.Construct(pos, destination, null);
            try
            {
                path.nnConstraint.graphMask = actor.GetNavGraphMask();
            }
            catch
            {
                path.nnConstraint.graphMask = GraphMask.everything;
            }

            AstarPath.StartPath(path, false, false);
            member.PendingPath = path;
        }
        catch
        {
        }
    }

    private static Vector3 PickCurrentWaypoint(CompanionMember member, Vector3 pos, Vector3 fallbackGoal)
    {
        if (member.PathWaypoints.Count == 0) return fallbackGoal;

        AdvanceReachedWaypoints(member, pos);

        if (member.PathWaypointIndex < member.PathWaypoints.Count)
        {
            return member.PathWaypoints[member.PathWaypointIndex];
        }

        return fallbackGoal;
    }

    private static void AdvanceReachedWaypoints(CompanionMember member, Vector3 pos)
    {
        float reachSqr = WaypointReachDist * WaypointReachDist;
        while (member.PathWaypointIndex < member.PathWaypoints.Count)
        {
            Vector3 wp = member.PathWaypoints[member.PathWaypointIndex];
            float dx = wp.x - pos.x;
            float dz = wp.z - pos.z;
            if (dx * dx + dz * dz <= reachSqr)
            {
                member.PathWaypointIndex++;
            }
            else
            {
                break;
            }
        }
    }

    private static Vector3 ComputeSquadSeparation(CompanionMember selfMember, Vector3 selfPos)
    {
        var members = SquadManager.ActiveMembers;
        Vector3 push = Vector3.zero;
        float radiusSqr = SeparationRadius * SeparationRadius;

        for (int i = 0; i < members.Count; i++)
        {
            var other = members[i];
            if (other == selfMember || other.LiveActor == null || other.LiveActor.IsDead()) continue;

            Vector3 diff = selfPos - other.LiveActor.Position();
            diff.y = 0f;
            float dSqr = diff.sqrMagnitude;
            if (dSqr > 0.001f && dSqr < radiusSqr)
            {
                float d = Mathf.Sqrt(dSqr);
                push += (diff / d) * ((SeparationRadius - d) / SeparationRadius);
            }
        }

        return push;
    }

    private static bool HandleStuckRecovery(
        CompanionMember member,
        VailActor actor,
        Vector3 pos,
        float goalDist,
        float stopDist,
        bool sameFloorEnough,
        Vector3 desiredDir,
        bool run,
        bool allowOuterGates,
        bool allowStuckGiveUp)
    {
        if (member.CurrentAnimSpeed <= 0.10f)
        {
            member.StuckCheckTime = 0f;
            return true;
        }

        if (member.StuckCheckTime <= 0f)
        {
            member.StuckCheckPos = pos;
            member.StuckCheckTime = Time.time + StuckCheckInterval;
            return true;
        }

        if (Time.time < member.StuckCheckTime) return true;

        float moved = Vector3.Distance(pos, member.StuckCheckPos);
        member.StuckCheckPos = pos;
        member.StuckCheckTime = Time.time + StuckCheckInterval;

        if (moved >= StuckMoveThreshold)
        {
            member.StuckStrikes = 0;
            return true;
        }

        member.StuckStrikes++;
        member.NextRepathTime = 0f;
        DoorController.TryOpenNearbyDoors(member, desiredDir, widerSearch: true, allowOuterGates: allowOuterGates);

        if (allowStuckGiveUp && sameFloorEnough && member.StuckStrikes >= 3 && goalDist <= stopDist + 4.0f)
        {
            EnterHoldState(member, member.PathGoal);
            return false;
        }

        if (run)
        {
            try
            {
                actor.CheckAutoJump();
            }
            catch
            {
            }
        }

        member.DetourSign = -member.DetourSign;
        member.DetourUntil = Time.time + 1.85f;
        return true;
    }
}
