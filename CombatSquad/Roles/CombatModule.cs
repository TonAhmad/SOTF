using CombatSquad.Config;
using CombatSquad.Core;
using CombatSquad.Data;
using CombatSquad.Network;
using Sons.Ai.Vail;
using Sons.Gameplay;
using Sons.Physics;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Roles;

public static class CombatModule
{
    private const float ScanInterval = 0.4f;
    private const float MaxFireAngleDegrees = 24f;

    public static VailActor AcquireTarget(CompanionMember member, Vector3 scanOrigin, float maxRange, bool includeAnimals)
    {
        var self = member.LiveActor;
        if (self == null || self.IsDead()) return null;

        if (member.CombatTarget != null &&
            !member.CombatTarget.IsDead() &&
            !member.CombatTarget.IsDying())
        {
            float curDist = (member.CombatTarget.Position() - self.Position()).magnitude;
            if (curDist <= maxRange * 1.35f)
            {
                return member.CombatTarget;
            }
        }

        if (Time.time < member.NextEnemyScanTime) return member.CombatTarget;
        member.NextEnemyScanTime = Time.time + ScanInterval;

        var active = VailActorManager.GetActiveActors();
        if (active == null) return null;

        VailActor best = null;
        float bestSqr = maxRange * maxRange;
        var selfPtr = self.Pointer;

        for (int i = 0; i < active.Length; i++)
        {
            var candidate = active[i];
            if (candidate == null || candidate.Pointer == selfPtr) continue;
            if (candidate.IsDead() || candidate.IsDying()) continue;
            if (SquadManager.IsFriendlyActor(candidate)) continue;

            var cls = candidate.ClassId;
            bool validEnemy = cls == VailActorClassId.Cannibal || cls == VailActorClassId.Creepy;
            bool validPrey = includeAnimals && cls == VailActorClassId.Animal;
            if (!validEnemy && !validPrey) continue;

            float dSqr = (candidate.Position() - scanOrigin).sqrMagnitude;
            if (dSqr < bestSqr)
            {
                bestSqr = dSqr;
                best = candidate;
            }
        }

        member.CombatTarget = best;
        return best;
    }

    public static void TickRangedCombat(CompanionMember member, VailActor target, float dt)
    {
        var actor = member.LiveActor;
        if (actor == null || target == null || target.IsDead()) return;

        var spec = SquadRoleInfo.GetWeaponSpec(member.Record.Weapon, member.Record.Role);
        member.EnsureHandItem(spec.ItemId, urgent: true);

        var anim = actor._animator;
        if (anim != null)
        {
            // Never trigger Robby's melee kick animation during ranged combat
            anim.SetBool("Attack", false);
        }

        Vector3 selfPos = actor.Position();
        Vector3 toTarget = target.Position() - selfPos;
        Vector3 flatDir = new(toTarget.x, 0f, toTarget.z);
        float dist = flatDir.magnitude;
        Vector3 flatNorm = flatDir.sqrMagnitude > 0.001f ? flatDir / dist : actor.transform.forward;

        Vector3 muzzlePos = SoldierAppearance.GetWeaponMuzzlePosition(actor, member.RobbyComponent, flatNorm);
        Vector3 aimPoint = target.Position() + Vector3.up * 1.15f;
        bool hasLos = HasClearLineOfSight(actor, target, muzzlePos, aimPoint);

        // Reposition via A* NavMesh if out of range or blocked by cover/palisade/door
        if (!hasLos || dist > spec.MaxRange)
        {
            member.AimPoseUntil = 0f;
            if (anim != null) anim.SetBool("PointAtEnemies", false);
            NavigationModule.NavigateToward(member, target.Position(), spec.PreferredRange, run: true, dt);
            return;
        }

        // Kite back if an enemy rushes straight into melee range while taking a snap shot when ready
        if (dist < spec.MinRange)
        {
            Vector3 kiteSpot = selfPos - flatNorm * 5.5f;
            NavigationModule.NavigateToward(member, kiteSpot, 1.0f, run: true, dt);
            TryFireShot(member, actor, target, spec, muzzlePos, aimPoint, dist, flatNorm);
            return;
        }

        // Hold firing stance facing the target
        if (anim != null)
        {
            anim.SetFloat("Speed", 0f);
            anim.SetBool("PushDoor", false);
            anim.SetBool("PointAtEnemies", true);
        }
        member.AimPoseUntil = Time.time + 0.6f;

        if (flatNorm.sqrMagnitude > 0.01f)
        {
            actor._goalRotation = Quaternion.LookRotation(flatNorm);
        }

        TryFireShot(member, actor, target, spec, muzzlePos, aimPoint, dist, flatNorm);
    }

    private static void TryFireShot(
        CompanionMember member,
        VailActor actor,
        VailActor target,
        RangedWeaponSpec spec,
        Vector3 muzzlePos,
        Vector3 aimPoint,
        float dist,
        Vector3 flatNorm)
    {
        if (Time.time < member.NextAttackTime) return;

        Vector3 forward = actor.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude > 0.01f && Vector3.Angle(forward.normalized, flatNorm) > MaxFireAngleDegrees)
        {
            return;
        }

        member.NextAttackTime = Time.time + spec.FireCooldown * UnityEngine.Random.Range(0.92f, 1.08f);

        float travelTime = System.Math.Clamp(dist / spec.ProjectileSpeed, 0.03f, 0.25f);
        float dmg = spec.BaseDamage * SquadConfig.GetDamageMultiplier();

        ProjectileFx.FireVisualShot(muzzlePos, aimPoint, spec.Style, playAudio: true);
        SquadNet.Event.BroadcastShotFx(muzzlePos, aimPoint, spec.Style);
        ProjectileFx.ScheduleHitImpact(target, dmg, (aimPoint - muzzlePos).normalized, travelTime);
    }

    private static bool HasClearLineOfSight(VailActor self, VailActor target, Vector3 muzzlePos, Vector3 aimPoint)
    {
        Vector3 delta = aimPoint - muzzlePos;
        float dist = delta.magnitude;
        if (dist <= 1.2f) return true;

        var hits = Physics.RaycastAll(muzzlePos, delta / dist, dist - 0.35f, ~0, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return true;

        var selfPtr = self.Pointer;
        var targetPtr = target.Pointer;

        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i].collider;
            if (col == null || col.isTrigger) continue;

            var hitActor = col.GetComponentInParent<VailActor>();
            if (hitActor != null)
            {
                if (hitActor.Pointer == selfPtr || hitActor.Pointer == targetPtr) continue;
                if (SquadManager.IsFriendlyActor(hitActor)) continue;
                return false;
            }

            return false;
        }

        return true;
    }

    public static bool SteerToward(CompanionMember member, Vector3 targetPos, float stopDist, bool run, float dt) =>
        NavigationModule.NavigateToward(member, targetPos, stopDist, run, dt);

    public static bool TickDownedRecovery(CompanionMember member, float dt)
    {
        var actor = member.LiveActor;
        if (actor == null || member.Record.IsPendingRescue) return false;

        bool isDown = actor.IsDying() ||
                      (member.RobbyComponent != null && member.RobbyComponent._injuredState == Robby.InjuredState.Injured);

        if (!isDown)
        {
            member.DownedTimer = 0f;
            return false;
        }

        member.SetModControlled(true);
        var anim = actor._animator;
        if (anim != null)
        {
            anim.SetBool("Attack", false);
            anim.SetBool("PointAtEnemies", false);
            anim.SetFloat("Speed", 0f);
        }

        member.DownedTimer += dt;
        if (member.DownedTimer >= SquadConfig.GetAutoReviveSeconds())
        {
            ReviveSoldier(member);
        }

        return true;
    }

    public static void ReviveSoldier(CompanionMember member)
    {
        var actor = member.LiveActor;
        if (actor == null || actor.IsDead()) return;

        float healAmt = System.Math.Max(30f, actor.GetMaxHealth() * 0.6f);
        actor.DamageActor(-healAmt, true);
        actor.SetCurrentState(Sons.Ai.Vail.State.World, false);

        if (member.RobbyComponent != null)
        {
            member.RobbyComponent.SetInjuredState(Robby.InjuredState.None);
        }

        var anim = actor._animator;
        if (anim != null)
        {
            anim.SetBool("Dying", false);
            anim.SetBool("injured", false);
        }

        member.DownedTimer = 0f;
    }

    public static void CheckCatchUpTeleport(CompanionMember member, Vector3 leaderPos, float maxDist)
    {
        var actor = member.LiveActor;
        if (actor == null || member.Record.IsPendingRescue) return;
        if ((actor.Position() - leaderPos).sqrMagnitude <= maxDist * maxDist) return;

        var cam = LocalPlayer.MainCamTr;
        Vector3 backDir = cam != null ? -cam.forward : Vector3.back;
        backDir.y = 0f;
        if (backDir.sqrMagnitude < 0.01f) backDir = Vector3.back;
        backDir.Normalize();

        Vector3 target = leaderPos + backDir * 8f;
        if (cam != null)
        {
            Vector3 toTarget = (target - cam.position).normalized;
            if (Vector3.Dot(cam.forward, toTarget) > 0.35f) return;
        }

        if (Terrain.activeTerrain != null)
        {
            target.y = Terrain.activeTerrain.SampleHeight(target) + Terrain.activeTerrain.transform.position.y + 0.1f;
        }

        if (WaterUtilities.WorldPositionDepthInWater(target, false) > 0.25f) return;

        actor.SetPositionAndRotation(target, Quaternion.LookRotation(-backDir), true);
        member.ClearNavPath();
    }

    public static void PlayFmodOneShot(string eventPath, Vector3 pos)
    {
        try
        {
            if (FMOD_StudioSystem.TryGetInstance(out var fmod, false) && fmod != null)
            {
                fmod.PlayOneShot(eventPath, pos, null);
            }
        }
        catch
        {
        }
    }
}
