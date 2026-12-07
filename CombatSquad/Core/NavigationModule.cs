using Pathfinding;
using Sons.Ai.Vail;
using UnityEngine;

namespace CombatSquad.Core;

public static class NavigationModule
{
    private const float WalkAnimSpeed = 0.30f;
    private const float RunAnimSpeed = 0.88f;
    private const float WaypointReachDist = 1.25f;
    private const float RepathInterval = 1.40f;
    private const float RepathGoalShiftSqr = 9.0f;
    private const float StuckCheckInterval = 1.60f;
    private const float StuckMoveThreshold = 0.45f;
    private const float ObstacleRayLength = 1.55f;
    private const float SeparationRadius = 1.65f;
    private const float ResumeDistancePadding = 2.80f;

    public static bool NavigateToward(
        CompanionMember member,
        Vector3 destination,
        float stopDist,
        bool run,
        float dt,
        float hysteresisPadding = ResumeDistancePadding)
    {
        var actor = member?.LiveActor;
        if (actor == null) return false;

        var anim = actor._animator;
        Vector3 pos = actor.Position();
        Vector3 toGoal = destination - pos;
        Vector3 flatToGoal = new(toGoal.x, 0f, toGoal.z);
        float goalDist = flatToGoal.magnitude;

        // Arrival hysteresis: once settled near a destination, stay completely still inside the deadzone
        if (member.IsHoldingAtGoal)
        {
            if (goalDist <= stopDist + hysteresisPadding)
            {
                StopInPlace(anim);
                return true;
            }
            member.IsHoldingAtGoal = false;
        }

        if (goalDist <= stopDist)
        {
            EnterHoldState(member, destination, anim);
            return true;
        }

        PollPendingPath(member, pos);
        RequestPathIfNeeded(member, actor, pos, destination);

        // If A* path reached its final walkable node near an obstructed object (log rack, wall, rock), stop calmly
        if (member.PathWaypoints.Count > 0 &&
            member.PathWaypointIndex >= member.PathWaypoints.Count &&
            goalDist <= stopDist + 2.2f)
        {
            EnterHoldState(member, destination, anim);
            return true;
        }

        Vector3 steerTarget = PickCurrentWaypoint(member, pos, destination);
        Vector3 toWaypoint = steerTarget - pos;
        Vector3 flatDir = new(toWaypoint.x, 0f, toWaypoint.z);
        if (flatDir.sqrMagnitude < 0.01f)
        {
            flatDir = flatToGoal;
        }

        Vector3 desiredDir = flatDir.sqrMagnitude > 0.001f ? flatDir.normalized : actor.transform.forward;
        bool allowOuterGates = !member.IsBaseAnchored;

        // Open interior house doors always, and outer palisade gates only when not base-anchored
        DoorController.TryOpenNearbyDoors(member, desiredDir, widerSearch: false, allowOuterGates: allowOuterGates);

        // Local obstacle whisker avoidance
        Vector3 avoidedDir = ApplyLocalAvoidance(actor, pos, desiredDir, allowJump: run);

        // Soft squadmate separation while actively moving (never pushes parked idle soldiers)
        Vector3 sep = ComputeSquadSeparation(member, pos);
        Vector3 combinedDir = avoidedDir + sep * 0.35f;
        combinedDir.y = 0f;
        if (combinedDir.sqrMagnitude < 0.001f) combinedDir = desiredDir;
        combinedDir.Normalize();

        // Stuck detection + calm settle fallback
        if (!HandleStuckRecovery(member, actor, pos, goalDist, stopDist, desiredDir, allowOuterGates, anim))
        {
            return true;
        }

        if (Time.time < member.DetourUntil)
        {
            combinedDir = Quaternion.Euler(0f, 60f * member.DetourSign, 0f) * combinedDir;
            combinedDir.y = 0f;
            if (combinedDir.sqrMagnitude > 0.001f) combinedDir.Normalize();
        }

        actor._goalRotation = Quaternion.LookRotation(combinedDir);

        if (anim != null)
        {
            anim.SetBool("Hide", false);
            anim.SetBool("Cower", false);
            anim.SetBool("BackAway", false);
            anim.SetBool("Attack", false);
            if (Time.time >= member.AimPoseUntil)
            {
                anim.SetBool("PointAtEnemies", false);
            }
            anim.SetBool("PushDoor", Time.time < member.PushDoorUntil);
            anim.SetFloat("Speed", run ? RunAnimSpeed : WalkAnimSpeed);
        }

        return false;
    }

    private static void EnterHoldState(CompanionMember member, Vector3 destination, Animator anim)
    {
        member.IsHoldingAtGoal = true;
        member.LastHoldGoal = destination;
        member.ClearNavPath();
        StopInPlace(anim);
    }

    private static void StopInPlace(Animator anim)
    {
        if (anim == null) return;
        anim.SetFloat("Speed", 0f);
        anim.SetBool("PushDoor", false);
        anim.SetBool("Attack", false);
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
            int count = pending.vectorPath.Count;
            for (int i = 0; i < count; i++)
            {
                member.PathWaypoints.Add(pending.vectorPath[i]);
            }

            member.PathWaypointIndex = 0;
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

    private static Vector3 ApplyLocalAvoidance(VailActor actor, Vector3 pos, Vector3 desiredDir, bool allowJump)
    {
        Vector3 origin = pos + Vector3.up * 0.9f;
        bool centerBlocked = HasObstacleRay(actor, origin, desiredDir, ObstacleRayLength);
        if (!centerBlocked) return desiredDir;

        if (allowJump)
        {
            try
            {
                actor.CheckAutoJump();
            }
            catch
            {
            }
        }

        Vector3 leftDir = Quaternion.Euler(0f, -38f, 0f) * desiredDir;
        Vector3 rightDir = Quaternion.Euler(0f, 38f, 0f) * desiredDir;
        bool leftBlocked = HasObstacleRay(actor, origin, leftDir, ObstacleRayLength * 1.1f);
        bool rightBlocked = HasObstacleRay(actor, origin, rightDir, ObstacleRayLength * 1.1f);

        if (!leftBlocked && rightBlocked) return leftDir.normalized;
        if (!rightBlocked && leftBlocked) return rightDir.normalized;
        if (!leftBlocked && !rightBlocked) return leftDir.normalized;

        Vector3 wideLeft = Quaternion.Euler(0f, -75f, 0f) * desiredDir;
        if (!HasObstacleRay(actor, origin, wideLeft, ObstacleRayLength)) return wideLeft.normalized;

        return (Quaternion.Euler(0f, 75f, 0f) * desiredDir).normalized;
    }

    private static bool HasObstacleRay(VailActor self, Vector3 origin, Vector3 dir, float length)
    {
        var hits = Physics.RaycastAll(origin, dir, length, ~0, QueryTriggerInteraction.Ignore);
        if (hits == null) return false;

        var selfPtr = self.Pointer;
        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i].collider;
            if (col == null || col.isTrigger) continue;

            var hitActor = col.GetComponentInParent<VailActor>();
            if (hitActor != null && hitActor.Pointer == selfPtr) continue;
            if (hitActor != null) continue;

            return true;
        }
        return false;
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
        Vector3 desiredDir,
        bool allowOuterGates,
        Animator anim)
    {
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

        if (member.StuckStrikes >= 3 && goalDist <= stopDist + 4.0f)
        {
            EnterHoldState(member, member.PathGoal, anim);
            return false;
        }

        try
        {
            actor.CheckAutoJump();
        }
        catch
        {
        }

        member.DetourSign = -member.DetourSign;
        member.DetourUntil = Time.time + 1.10f;
        return true;
    }
}
