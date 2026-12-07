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
    private const float ScanInterval = 0.45f;
    private const float MaxFireAngleDegrees = 24f;
    private const float AnchoredBaseLeashRadius = 16f;
    private const float AnchoredTargetDropRadius = 18f;
    private const float BlindAggroMaxDist = 11f;
    private const float AnchoredBlindAggroMaxDist = 9f;

    public static VailActor AcquireTarget(CompanionMember member, Vector3 scanOrigin, float maxRange, bool includeAnimals)
    {
        if (member.Record.Role == SquadRole.Builder) return null;

        var self = member.LiveActor;
        if (self == null || self.IsDead()) return null;

        Vector3 selfPos = self.Position();
        bool anchored = member.IsBaseAnchored;
        Vector3 anchorPos = anchored ? member.AnchorOrCurrentPos(selfPos) : scanOrigin;

        if (member.CombatTarget != null &&
            !member.CombatTarget.IsDead() &&
            !member.CombatTarget.IsDying())
        {
            Vector3 curPos = member.CombatTarget.Position();
            float curDist = (curPos - selfPos).magnitude;
            bool withinLeash = !anchored || (curPos - anchorPos).sqrMagnitude <= AnchoredTargetDropRadius * AnchoredTargetDropRadius;
            if (curDist <= maxRange * 1.25f && withinLeash)
            {
                return member.CombatTarget;
            }
            member.CombatTarget = null;
        }

        if (Time.time < member.NextEnemyScanTime) return member.CombatTarget;
        member.NextEnemyScanTime = Time.time + ScanInterval;

        var active = VailActorManager.GetActiveActors();
        if (active == null) return null;

        VailActor best = null;
        float effectiveMaxRange = anchored ? System.Math.Min(maxRange, AnchoredBaseLeashRadius) : maxRange;
        float bestSqr = effectiveMaxRange * effectiveMaxRange;
        Vector3 effectiveOrigin = anchored ? anchorPos : scanOrigin;
        Vector3 eyePos = selfPos + Vector3.up * 1.45f;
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

            Vector3 candPos = candidate.Position();
            float dSqr = (candPos - effectiveOrigin).sqrMagnitude;
            if (dSqr >= bestSqr) continue;

            float blindLimit = anchored ? AnchoredBlindAggroMaxDist : BlindAggroMaxDist;
            float distToSelf = (candPos - selfPos).magnitude;
            if (distToSelf > blindLimit && !HasClearLineOfSight(self, candidate, eyePos, candPos + Vector3.up * 1.15f))
            {
                continue;
            }

            bestSqr = dSqr;
            best = candidate;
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
            anim.SetBool("Attack", false);
        }

        Vector3 selfPos = actor.Position();
        Vector3 targetPos = target.Position();
        Vector3 toTarget = targetPos - selfPos;
        Vector3 flatDir = new(toTarget.x, 0f, toTarget.z);
        float dist = flatDir.magnitude;
        Vector3 flatNorm = flatDir.sqrMagnitude > 0.001f ? flatDir / dist : actor.transform.forward;

        Vector3 muzzlePos = SoldierAppearance.GetWeaponMuzzlePosition(actor, member.RobbyComponent, flatNorm);
        Vector3 aimPoint = targetPos + Vector3.up * 1.15f;
        bool hasLos = HasClearLineOfSight(actor, target, muzzlePos, aimPoint);

        if (member.IsBaseAnchored)
        {
            Vector3 anchor = member.AnchorOrCurrentPos(selfPos);
            if (!hasLos && (targetPos - anchor).sqrMagnitude > AnchoredBaseLeashRadius * AnchoredBaseLeashRadius)
            {
                member.CombatTarget = null;
                return;
            }
        }

        if (!hasLos || dist > spec.MaxRange)
        {
            member.AimPoseUntil = 0f;
            if (anim != null) anim.SetBool("PointAtEnemies", false);

            Vector3 approachGoal = targetPos;
            if (member.IsBaseAnchored)
            {
                Vector3 anchor = member.AnchorOrCurrentPos(selfPos);
                Vector3 fromAnchor = targetPos - anchor;
                if (fromAnchor.magnitude > AnchoredBaseLeashRadius - 2f)
                {
                    approachGoal = anchor + fromAnchor.normalized * (AnchoredBaseLeashRadius - 2f);
                }
            }

            member.IsHoldingAtGoal = false;
            NavigationModule.NavigateToward(member, approachGoal, spec.PreferredRange, run: dist > spec.MaxRange + 4f, dt, hysteresisPadding: 1.5f);
            return;
        }

        if (dist < spec.MinRange)
        {
            if (Time.time >= member.NextKiteTime)
            {
                Vector3 kiteSpot = selfPos - flatNorm * 3.5f;
                if (member.IsBaseAnchored)
                {
                    Vector3 anchor = member.AnchorOrCurrentPos(selfPos);
                    Vector3 fromAnchor = kiteSpot - anchor;
                    if (fromAnchor.magnitude > AnchoredBaseLeashRadius - 1.5f)
                    {
                        kiteSpot = anchor + fromAnchor.normalized * (AnchoredBaseLeashRadius - 1.5f);
                    }
                }
                member.KiteDestination = kiteSpot;
                member.KiteUntil = Time.time + 1.1f;
                member.NextKiteTime = Time.time + 2.8f;
                member.IsHoldingAtGoal = false;
            }

            if (Time.time < member.KiteUntil)
            {
                NavigationModule.NavigateToward(member, member.KiteDestination, 0.9f, run: false, dt, hysteresisPadding: 0.6f);
                TryFireShot(member, actor, target, spec, muzzlePos, aimPoint, dist, flatNorm);
                return;
            }
        }

        member.LocomotionState = SoldierLocomotionState.EngagingRanged;
        member.TargetAnimSpeed = 0f;
        member.PushDoorUntil = 0f;
        member.AimPoseUntil = Time.time + 0.6f;

        if (anim != null)
        {
            anim.SetBool("PushDoor", false);
            anim.SetBool("PointAtEnemies", true);
        }

        if (flatNorm.sqrMagnitude > 0.01f)
        {
            member.DesiredRotation = Quaternion.LookRotation(flatNorm);
            member.HasDesiredRotation = true;
            actor._goalRotation = member.DesiredRotation;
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

    public static bool HasClearLineOfSight(VailActor self, VailActor target, Vector3 muzzlePos, Vector3 aimPoint)
    {
        Vector3 delta = aimPoint - muzzlePos;
        float dist = delta.magnitude;
        if (dist <= 1.2f) return true;

        int queryMask = ~NavigationModule.GetExcludedObstacleLayerMask();
        var hits = Physics.RaycastAll(muzzlePos, delta / dist, dist - 0.35f, queryMask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return true;

        var selfPtr = self.Pointer;
        var targetPtr = target != null ? target.Pointer : IntPtr.Zero;

        for (int i = 0; i < hits.Length; i++)
        {
            var col = hits[i].collider;
            if (col == null || col.isTrigger) continue;
            if (NavigationModule.IsPlayerCollider(col)) continue;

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

    public static bool TickDownedRecovery(CompanionMember member, float dt)
    {
        var actor = member.LiveActor;
        if (actor == null || member.Record.IsPendingRescue) return false;

        if (member.IsInvulnerableBuilder)
        {
            if (actor.IsDying() ||
                actor.GetHealth() < actor.GetMaxHealth() ||
                (member.RobbyComponent != null && member.RobbyComponent._injuredState != Robby.InjuredState.None))
            {
                ReviveSoldier(member);
            }
            return false;
        }

        bool isDown = actor.IsDying() ||
                      (member.RobbyComponent != null && member.RobbyComponent._injuredState == Robby.InjuredState.Injured);

        if (!isDown)
        {
            member.DownedTimer = 0f;
            return false;
        }

        member.SetModControlled(true);
        member.TargetAnimSpeed = 0f;
        member.CurrentAnimSpeed = 0f;
        member.LocomotionState = SoldierLocomotionState.IdleAtPost;
        var anim = actor._animator;
        if (anim != null)
        {
            anim.SetBool("Attack", false);
            anim.SetBool("PointAtEnemies", false);
            anim.SetFloat("Speed", 0f);
            anim.SetFloat("Direction", 0f);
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

        float healAmt = System.Math.Max(50f, actor.GetMaxHealth());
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
