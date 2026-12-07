using CombatSquad.Config;
using CombatSquad.Core;
using CombatSquad.Data;
using RedLoader;
using Sons.Ai.Vail;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Roles;

public static class RoleBehaviorFactory
{
    private static readonly IRoleBehavior Soldier = new SoldierRoleBehavior();
    private static readonly IRoleBehavior Builder = new BuilderRoleBehavior();

    public static IRoleBehavior Get(SquadRole role) =>
        role == SquadRole.Builder ? Builder : Soldier;
}

internal static class RoleHelpers
{
    private static readonly float[] RadiusFactors = { 1.0f, 0.65f, 0.40f };
    private static readonly float[] AngleOffsetsDeg = { 0f, 35f, -35f, 75f, -75f };

    public static Vector3 GetLeaderPosition(Vector3 fallback)
    {
        if (LocalPlayer.Transform != null) return LocalPlayer.Transform.position;
        if (PlayerTracker.Instance?.AllPlayers != null)
        {
            for (int i = 0; i < PlayerTracker.Instance.AllPlayers.Count; i++)
            {
                var p = PlayerTracker.Instance.AllPlayers[i];
                if (p != null) return p.transform.position;
            }
        }
        return fallback;
    }

    public static Vector3 GetCachedPostSpot(CompanionMember member, Vector3 anchor, float radius)
    {
        if (member.HasCachedPost && (anchor - member.CachedPostAnchor).sqrMagnitude <= 1.0f)
        {
            return member.CachedPostSpot;
        }

        Vector3 computed = GetFormationSpot(member, anchor, radius);
        member.CachedPostAnchor = anchor;
        member.CachedPostSpot = computed;
        member.HasCachedPost = true;
        return computed;
    }

    public static Vector3 GetFormationSpot(CompanionMember member, Vector3 center, float radius)
    {
        int slot = System.Math.Abs(member.Record.UniqueId) % 9;
        float baseAngle = slot * (Mathf.PI * 2f / 9f);

        for (int r = 0; r < RadiusFactors.Length; r++)
        {
            float rad = radius * RadiusFactors[r];
            for (int a = 0; a < AngleOffsetsDeg.Length; a++)
            {
                float ang = baseAngle + AngleOffsetsDeg[a] * Mathf.Deg2Rad;
                Vector3 candidate = center + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                if (HasClearSpotRay(center, candidate))
                {
                    return candidate;
                }
            }
        }

        return center;
    }

    private static bool HasClearSpotRay(Vector3 from, Vector3 to)
    {
        Vector3 start = from + Vector3.up * 1.1f;
        Vector3 end = to + Vector3.up * 1.1f;
        Vector3 delta = end - start;
        float dist = delta.magnitude;
        if (dist <= 0.35f) return true;

        int queryMask = ~NavigationModule.GetExcludedObstacleLayerMask();
        var hits = Physics.RaycastAll(start, delta / dist, dist, queryMask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return true;

        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i].collider;
            if (col == null || col.isTrigger) continue;
            if (NavigationModule.IsPlayerCollider(col)) continue;
            if (col.GetComponentInParent<VailActor>() != null) continue;
            return false;
        }
        return true;
    }

    public static void HoldAtStation(CompanionMember member, Vector3 targetPos)
    {
        member.LocomotionState = SoldierLocomotionState.WorkingAtStation;
        member.TargetAnimSpeed = 0f;
        member.PushDoorUntil = 0f;

        if (member.LiveActor != null)
        {
            Vector3 flat = targetPos - member.LiveActor.Position();
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.01f)
            {
                member.DesiredRotation = Quaternion.LookRotation(flat.normalized);
                member.HasDesiredRotation = true;
            }
        }
    }
}

public sealed class BuilderRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Builder;

    public bool Tick(CompanionMember member, float dt)
    {
        var actor = member.LiveActor;
        if (actor == null) return false;

        Vector3 pos = actor.Position();
        var anim = actor._animator;

        // Invulnerable, 100% peaceful Builder: never fights, always holds RepairTool
        member.CombatTarget = null;
        member.SetModControlled(true);
        member.EnsureHandItem(ItemTools.Identifiers.RepairTool);

        Vector3 baseAnchor = BaseAnchorTracker.GetBaseOrFallback(member.AnchorOrCurrentPos(pos));
        float scanRadius = SquadConfig.GetBuilderBaseRadius();
        bool autoBuild = SquadConfig.IsBuilderAutoBuildEnabled();

        // 1. Prioritize active player blueprints inside the base (2D horizontal radius)
        var blueprint = autoBuild ? WorldCache.FindNearestBlueprint(baseAnchor, pos, scanRadius) : null;
        if (blueprint != null && WorldCache.TryGetNextBlueprintIngredient(blueprint, out int nextId, out Vector3 piecePos))
        {
            int bpId = blueprint.GetInstanceID();
            float flatToBp = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(piecePos.x, piecePos.z));

            if (member.ActiveBlueprintId != bpId)
            {
                member.ActiveBlueprintId = bpId;
                member.BlueprintFailStrikes = 0;
                member.IsHoldingAtGoal = false;
                member.ClearNavPath();
                member.RoleWorkTimer = 0f;
                member.BlueprintBestDist = Vector3.Distance(pos, piecePos);
                member.BlueprintLastProgressTime = Time.time;
                member.LoggedFirstBlueprintAdd = false;
                RLog.Msg($"[CombatSquad][Builder] {member.Record.Callsign} targeting {blueprint.gameObject.name} (id={bpId}, flat={flatToBp:F1}m, dy={piecePos.y - pos.y:+0.0;-0.0}m, nextItem={nextId}, radius={scanRadius:F0}m)");
            }
            member.LastBuilderLogKey = $"bp:{bpId}";

            float edgeStopDist = 2.8f;
            if (Vector3.SqrMagnitude(piecePos - blueprint.transform.position) <= 0.04f)
            {
                float diameter = 1.5f;
                try { diameter = System.Math.Max(1.0f, blueprint.GetMaxDiameter()); } catch { }
                edgeStopDist = Mathf.Clamp(diameter * 0.5f + 1.1f, 2.4f, 5.2f);
            }

            bool arrived = NavigationModule.NavigateToward(
                member,
                piecePos,
                stopDist: edgeStopDist,
                run: false,
                dt: dt,
                hysteresisPadding: 1.4f,
                maxAnchorRadius: scanRadius,
                allowStuckGiveUp: false);

            float flatDist = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(piecePos.x, piecePos.z));
            bool reachFallback = !arrived &&
                                 flatDist <= edgeStopDist + 4.5f &&
                                 Mathf.Abs(piecePos.y - pos.y) <= 4.0f &&
                                 member.StuckStrikes >= 2;

            if (!arrived && !reachFallback)
            {
                float dist3d = Vector3.Distance(pos, piecePos);
                if (dist3d < member.BlueprintBestDist - 1.25f)
                {
                    member.BlueprintBestDist = dist3d;
                    member.BlueprintLastProgressTime = Time.time;
                }
                else if (Time.time - member.BlueprintLastProgressTime >= 5.5f && Time.time >= member.NextBuilderWarpTime)
                {
                    BaseAnchorTracker.TryFindBlueprintWorkSpot(piecePos, blueprint, out Vector3 workSpot);
                    Vector3 face = piecePos - workSpot;
                    face.y = 0f;
                    Quaternion lookRot = face.sqrMagnitude > 0.01f ? Quaternion.LookRotation(face.normalized) : actor.transform.rotation;

                    actor.SetPositionAndRotation(workSpot, lookRot, true);
                    member.ClearNavPath();
                    member.IsHoldingAtGoal = false;
                    member.BlueprintBestDist = Vector3.Distance(workSpot, piecePos);
                    member.BlueprintLastProgressTime = Time.time;
                    member.NextBuilderWarpTime = Time.time + 5.0f;
                    RLog.Msg($"[CombatSquad][Builder] {member.Record.Callsign} relocated next to {blueprint.gameObject.name} (blocked 5.5s, was {dist3d:F1}m away)");

                    pos = workSpot;
                    flatDist = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(piecePos.x, piecePos.z));
                    if (flatDist <= edgeStopDist + 1.5f && Mathf.Abs(piecePos.y - pos.y) <= 3.0f)
                    {
                        arrived = true;
                    }
                }
            }

            if (arrived || reachFallback)
            {
                RoleHelpers.HoldAtStation(member, piecePos);
                if (anim != null) anim.SetBool("Repair", true);

                member.RoleWorkTimer += dt;
                float swingInterval = SquadConfig.GetBuilderSwingInterval();
                if (member.RoleWorkTimer >= swingInterval)
                {
                    member.RoleWorkTimer = 0f;
                    bool added = WorldCache.TryContributeToBlueprint(blueprint, nextId, out int usedId);
                    if (added)
                    {
                        member.BlueprintFailStrikes = 0;
                        if (!member.LoggedFirstBlueprintAdd)
                        {
                            member.LoggedFirstBlueprintAdd = true;
                            RLog.Msg($"[CombatSquad][Builder] {member.Record.Callsign} building {blueprint.gameObject.name} (added itemId={usedId})");
                        }
                        CombatModule.PlayFmodOneShot("event:/combat/weapons/stick/stick_dirt", piecePos);
                        if (WorldCache.IsBlueprintCompleteSafe(blueprint))
                        {
                            if (anim != null) anim.SetBool("Repair", false);
                            RLog.Msg($"[CombatSquad][Builder] {member.Record.Callsign} completed {blueprint.gameObject.name} (id={bpId})");
                            member.ActiveBlueprintId = 0;
                            member.IsHoldingAtGoal = false;
                        }
                    }
                    else
                    {
                        member.BlueprintFailStrikes++;
                        if (member.BlueprintFailStrikes >= 3)
                        {
                            WorldCache.TemporarilySkipBlueprint(bpId, 12f);
                            RLog.Warning($"[CombatSquad][Builder] {member.Record.Callsign} could not add any ingredient to {blueprint.gameObject.name} (id={bpId}, nextId={nextId}) — skipping 12s.");
                            if (anim != null) anim.SetBool("Repair", false);
                            member.ActiveBlueprintId = 0;
                            member.BlueprintFailStrikes = 0;
                            member.IsHoldingAtGoal = false;
                            member.ClearNavPath();
                        }
                    }
                }
            }
            else if (anim != null)
            {
                anim.SetBool("Repair", false);
            }
            return true;
        }

        // 2. Repair damaged structures inside the base
        var damaged = autoBuild ? WorldCache.FindNearestDamagedStructure(baseAnchor, pos, scanRadius) : null;
        if (damaged != null)
        {
            member.ActiveBlueprintId = 0;
            member.LastBuilderLogKey = $"repair:{damaged.GetInstanceID()}";
            if (NavigationModule.NavigateToward(
                member,
                damaged.transform.position,
                stopDist: 2.5f,
                run: false,
                dt: dt,
                hysteresisPadding: 1.5f,
                maxAnchorRadius: scanRadius,
                allowStuckGiveUp: false))
            {
                RoleHelpers.HoldAtStation(member, damaged.transform.position);
                if (anim != null) anim.SetBool("Repair", true);

                member.RoleWorkTimer += dt;
                if (member.RoleWorkTimer >= 1.0f)
                {
                    member.RoleWorkTimer = 0f;
                    damaged._currentHp = System.Math.Min(damaged._structureHp, damaged._currentHp + 40);
                    CombatModule.PlayFmodOneShot("event:/combat/weapons/stick/stick_dirt", damaged.transform.position);
                    if (damaged._currentHp >= damaged._structureHp && anim != null)
                    {
                        anim.SetBool("Repair", false);
                    }
                }
            }
            else if (anim != null)
            {
                anim.SetBool("Repair", false);
            }
            return true;
        }

        // 3. No blueprints or repairs (or Auto-Build paused): settle calmly at base post (zero roaming!)
        if (anim != null) anim.SetBool("Repair", false);
        member.ActiveBlueprintId = 0;
        member.RoleWorkTimer = 0f;
        if (!autoBuild)
        {
            if (member.LastBuilderLogKey != "paused")
            {
                member.LastBuilderLogKey = "paused";
                RLog.Msg($"[CombatSquad][Builder] {member.Record.Callsign} paused at base (Auto-Build OFF).");
            }
        }
        else if (member.LastBuilderLogKey != "idle")
        {
            member.LastBuilderLogKey = "idle";
            RLog.Msg($"[CombatSquad][Builder] {member.Record.Callsign} idle at base (cachedBlueprints={WorldCache.BlueprintNodes.Count}, base=({baseAnchor.x:F1},{baseAnchor.y:F1},{baseAnchor.z:F1}), pos=({pos.x:F1},{pos.y:F1},{pos.z:F1}), radius={scanRadius:F0}m)");
        }

        Vector3 idleAnchor = baseAnchor;
        var terrain = Terrain.activeTerrain;
        if (terrain != null)
        {
            float terrainY = terrain.SampleHeight(baseAnchor) + terrain.transform.position.y;
            if (baseAnchor.y > terrainY + 1.8f && Mathf.Abs(pos.y - baseAnchor.y) > 2.0f)
            {
                idleAnchor = new Vector3(baseAnchor.x, terrainY, baseAnchor.z);
            }
        }

        Vector3 post = RoleHelpers.GetCachedPostSpot(member, idleAnchor, 2.4f);
        NavigationModule.NavigateToward(
            member,
            post,
            stopDist: NavigationModule.ArriveRadiusAnchor,
            run: false,
            dt: dt,
            hysteresisPadding: NavigationModule.ResumeRadiusAnchor,
            maxAnchorRadius: scanRadius);
        return true;
    }
}

public sealed class SoldierRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Soldier;

    public bool Tick(CompanionMember member, float dt)
    {
        var actor = member.LiveActor;
        if (actor == null) return false;

        Vector3 pos = actor.Position();
        var anim = actor._animator;
        if (anim != null) anim.SetBool("Repair", false);

        member.SetModControlled(true);

        // Mode A: Stay at Base (calm guard inside 16m base perimeter, outer gates locked)
        if (member.Record.Order == SquadOrder.StayAtBase)
        {
            Vector3 anchor = BaseAnchorTracker.GetBaseOrFallback(member.AnchorOrCurrentPos(pos));
            var enemy = CombatModule.AcquireTarget(member, anchor, 18f, includeAnimals: false);
            if (enemy != null)
            {
                CombatModule.TickRangedCombat(member, enemy, dt);
                return true;
            }

            var spec = SquadRoleInfo.GetWeaponSpec(member.Record.Weapon, member.Record.Role);
            member.EnsureHandItem(spec.ItemId);

            Vector3 post = RoleHelpers.GetCachedPostSpot(member, anchor, 2.6f);
            NavigationModule.NavigateToward(
                member,
                post,
                stopDist: NavigationModule.ArriveRadiusAnchor,
                run: (pos - post).sqrMagnitude > 196f,
                dt: dt,
                hysteresisPadding: NavigationModule.ResumeRadiusAnchor);
            return true;
        }

        // Mode B: Accompany Player wherever they go (opens gates/doors to stay with you)
        var threat = CombatModule.AcquireTarget(member, pos, 26f, includeAnimals: false);
        if (threat != null)
        {
            CombatModule.TickRangedCombat(member, threat, dt);
            return true;
        }

        var weaponSpec = SquadRoleInfo.GetWeaponSpec(member.Record.Weapon, member.Record.Role);
        member.EnsureHandItem(weaponSpec.ItemId);

        Vector3 leaderPos = RoleHelpers.GetLeaderPosition(pos);
        CombatModule.CheckCatchUpTeleport(member, leaderPos, 45f);

        float leaderDistSqr = (pos - leaderPos).sqrMagnitude;
        if (member.IsHoldingAtGoal &&
            leaderDistSqr <= NavigationModule.ResumeRadiusFollow * NavigationModule.ResumeRadiusFollow)
        {
            NavigationModule.StopAtPost(member);
            return true;
        }

        Vector3 spot = RoleHelpers.GetCachedPostSpot(member, leaderPos, 3.2f);
        NavigationModule.NavigateToward(
            member,
            spot,
            stopDist: NavigationModule.ArriveRadiusFollow,
            run: leaderDistSqr > 144f,
            dt: dt,
            hysteresisPadding: NavigationModule.ResumeRadiusFollow);
        return true;
    }
}
