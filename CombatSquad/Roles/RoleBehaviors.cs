using CombatSquad.Core;
using CombatSquad.Data;
using Sons.Ai.Vail;
using Sons.Gameplay;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Roles;

public static class RoleBehaviorFactory
{
    private static readonly Dictionary<SquadRole, IRoleBehavior> Map = new()
    {
        { SquadRole.Soldier, new SoldierRoleBehavior() },
        { SquadRole.Guard, new GuardRoleBehavior() },
        { SquadRole.Hunter, new HunterRoleBehavior() },
        { SquadRole.Builder, new BuilderRoleBehavior() },
        { SquadRole.Cook, new CookRoleBehavior() },
        { SquadRole.Gatherer, new GathererRoleBehavior() },
        { SquadRole.Medic, new MedicRoleBehavior() }
    };

    public static IRoleBehavior Get(SquadRole role) =>
        Map.TryGetValue(role, out var b) ? b : Map[SquadRole.Soldier];
}

internal static class RoleHelpers
{
    public static Vector3 GetLeaderPosition(Vector3 fallback)
    {
        if (LocalPlayer.Transform != null) return LocalPlayer.Transform.position;
        if (PlayerTracker.Instance != null && PlayerTracker.Instance.AllPlayers != null)
        {
            for (int i = 0; i < PlayerTracker.Instance.AllPlayers.Count; i++)
            {
                var p = PlayerTracker.Instance.AllPlayers[i];
                if (p != null) return p.transform.position;
            }
        }
        return fallback;
    }

    public static Vector3 GetFormationSpot(CompanionMember member, Vector3 center, float radius)
    {
        int slot = System.Math.Abs(member.Record.UniqueId) % 9;
        float angle = slot * (Mathf.PI * 2f / 9f);
        return center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
    }

    public static void EnsureCombatWeapon(CompanionMember member, bool urgent = false)
    {
        var spec = SquadRoleInfo.GetWeaponSpec(member.Record.Weapon, member.Record.Role);
        member.EnsureHandItem(spec.ItemId, urgent);
    }

    public static bool EscortOrHold(CompanionMember member, float dt)
    {
        EnsureCombatWeapon(member);
        var actor = member.LiveActor;
        Vector3 pos = actor.Position();

        if (member.Record.HasAnchor)
        {
            Vector3 post = GetFormationSpot(member, member.AnchorOrCurrentPos(pos), 3.2f);
            member.SetModControlled(true);
            NavigationModule.NavigateToward(member, post, 1.9f, run: (pos - post).sqrMagnitude > 81f, dt);
            return true;
        }

        Vector3 leaderPos = GetLeaderPosition(pos);
        Vector3 spot = GetFormationSpot(member, leaderPos, 5.2f);
        member.SetModControlled(true);
        CombatModule.CheckCatchUpTeleport(member, leaderPos, 48f);
        NavigationModule.NavigateToward(member, spot, 2.2f, run: (pos - leaderPos).sqrMagnitude > 144f, dt);
        return true;
    }

    public static bool HandleOrderOverride(CompanionMember member, float dt)
    {
        var order = member.Record.Order;
        var pos = member.LiveActor.Position();
        Vector3 leaderPos = GetLeaderPosition(pos);

        if (order == SquadOrder.Passive)
        {
            member.CombatTarget = null;
            member.SetModControlled(true);
            EnsureCombatWeapon(member);
            var anim = member.LiveActor._animator;
            if (anim != null)
            {
                anim.SetBool("Attack", false);
                anim.SetBool("PointAtEnemies", false);
                anim.SetBool("PushDoor", false);
                anim.SetBool("Repair", false);
                anim.SetBool("BuildFire", false);
                anim.SetBool("ClearBrush", false);
                anim.SetFloat("Speed", 0f);
            }
            return true;
        }

        if (order == SquadOrder.Attack)
        {
            var enemy = CombatModule.AcquireTarget(member, pos, 36f, includeAnimals: false);
            if (enemy != null)
            {
                member.SetModControlled(true);
                CombatModule.TickRangedCombat(member, enemy, dt);
                return true;
            }
            EnsureCombatWeapon(member);
            Vector3 spot = GetFormationSpot(member, leaderPos, 5.2f);
            member.SetModControlled(true);
            NavigationModule.NavigateToward(member, spot, 2.2f, run: true, dt);
            return true;
        }

        if (order == SquadOrder.Follow)
        {
            float range = SquadRoleInfo.Get(member.Record.Role).AggroRange;
            var enemy = CombatModule.AcquireTarget(member, pos, range, includeAnimals: false);
            if (enemy != null)
            {
                member.SetModControlled(true);
                CombatModule.TickRangedCombat(member, enemy, dt);
                return true;
            }
            EnsureCombatWeapon(member);
            Vector3 spot = GetFormationSpot(member, leaderPos, 5.2f);
            member.SetModControlled(true);
            CombatModule.CheckCatchUpTeleport(member, leaderPos, 48f);
            NavigationModule.NavigateToward(member, spot, 2.2f, run: (pos - leaderPos).sqrMagnitude > 144f, dt);
            return true;
        }

        if (order == SquadOrder.GuardHere)
        {
            Vector3 anchor = member.AnchorOrCurrentPos(pos);
            var enemy = CombatModule.AcquireTarget(member, anchor, 30f, includeAnimals: false);
            if (enemy != null)
            {
                member.SetModControlled(true);
                CombatModule.TickRangedCombat(member, enemy, dt);
                return true;
            }
            EnsureCombatWeapon(member);
            Vector3 post = GetFormationSpot(member, anchor, 3.2f);
            member.SetModControlled(true);
            NavigationModule.NavigateToward(member, post, 1.9f, run: (pos - post).sqrMagnitude > 64f, dt);
            return true;
        }

        return false;
    }
}

public sealed class SoldierRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Soldier;

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        var enemy = CombatModule.AcquireTarget(member, actor.Position(), 26f, includeAnimals: false);
        if (enemy != null)
        {
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, enemy, dt);
            return true;
        }

        return RoleHelpers.EscortOrHold(member, dt);
    }
}

public sealed class GuardRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Guard;

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        Vector3 pos = actor.Position();
        Vector3 leaderPos = RoleHelpers.GetLeaderPosition(pos);
        Vector3 scanCenter = member.Record.HasAnchor ? member.AnchorOrCurrentPos(pos) : leaderPos;

        var enemy = CombatModule.AcquireTarget(member, scanCenter, 30f, includeAnimals: false)
                 ?? CombatModule.AcquireTarget(member, pos, 28f, includeAnimals: false);

        if (enemy != null)
        {
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, enemy, dt);
            return true;
        }

        return RoleHelpers.EscortOrHold(member, dt);
    }
}

public sealed class HunterRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Hunter;

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        Vector3 pos = actor.Position();

        var hostile = CombatModule.AcquireTarget(member, pos, 24f, includeAnimals: false);
        if (hostile != null && hostile.ClassId != VailActorClassId.Animal)
        {
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, hostile, dt);
            return true;
        }

        if (member.CarriedItemId != 0)
        {
            member.SetModControlled(true);
            member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Hunter, altTool: true));
            var rack = WorldCache.FindNearestDryingRack(pos, 45f, requireOpenHook: true);
            Vector3 dropDest = rack != null ? rack.transform.position : member.AnchorOrCurrentPos(RoleHelpers.GetLeaderPosition(pos));

            if (NavigationModule.NavigateToward(member, dropDest, 2.4f, run: false, dt))
            {
                if (rack != null)
                {
                    rack.Sons_Ai_Vail_Inventory_IVailDropTarget_TryAddItem(member.CarriedItemId, 1);
                }
                else
                {
                    VailWorldSimulation.TryDropItem(actor, member.CarriedItemId, pos + actor.transform.forward * 1.1f + Vector3.up * 0.4f, Quaternion.identity);
                }
                CombatModule.PlayFmodOneShot("event:/SotF Events/player sounds/Inv/Pickups/pickup_Fish", pos);
                member.CarriedItemId = 0;
                member.RoleCooldownUntil = Time.time + 12f;
                RoleHelpers.EnsureCombatWeapon(member);
            }
            return true;
        }

        if (Time.time >= member.RoleCooldownUntil)
        {
            var prey = CombatModule.AcquireTarget(member, pos, 36f, includeAnimals: true);
            if (prey != null && prey.ClassId == VailActorClassId.Animal)
            {
                member.SetModControlled(true);
                float prevHp = prey.GetHealth();
                CombatModule.TickRangedCombat(member, prey, dt);
                if (prey.IsDead() || (prevHp > 0f && prey.GetHealth() <= 0f))
                {
                    member.CarriedItemId = ItemTools.Identifiers.Meat;
                    member.CombatTarget = null;
                }
                return true;
            }

            var rack = WorldCache.FindNearestDryingRack(pos, 45f, requireOpenHook: true);
            if (rack != null)
            {
                RoleHelpers.EnsureCombatWeapon(member);
                if (!member.HasWorkSubGoal)
                {
                    float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                    member.WorkSubGoal = rack.transform.position + new Vector3(Mathf.Cos(angle) * 14f, 0f, Mathf.Sin(angle) * 14f);
                    member.HasWorkSubGoal = true;
                    member.RoleWorkTimer = 0f;
                }

                member.SetModControlled(true);
                if (NavigationModule.NavigateToward(member, member.WorkSubGoal, 2.2f, run: false, dt))
                {
                    member.RoleWorkTimer += dt;
                    if (member.RoleWorkTimer >= 3.5f)
                    {
                        member.HasWorkSubGoal = false;
                        member.CarriedItemId = UnityEngine.Random.value > 0.45f
                            ? ItemTools.Identifiers.Meat
                            : ItemTools.Identifiers.Fish;
                    }
                }
                return true;
            }
        }

        return RoleHelpers.EscortOrHold(member, dt);
    }
}

public sealed class BuilderRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Builder;

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        Vector3 pos = actor.Position();
        var anim = actor._animator;

        var enemy = CombatModule.AcquireTarget(member, pos, 18f, includeAnimals: false);
        if (enemy != null)
        {
            if (anim != null) anim.SetBool("Repair", false);
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, enemy, dt);
            return true;
        }

        Vector3 searchOrigin = member.AnchorOrCurrentPos(RoleHelpers.GetLeaderPosition(pos));
        var blueprint = WorldCache.FindNearestBlueprint(searchOrigin, 42f);
        if (blueprint != null)
        {
            member.SetModControlled(true);
            member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Builder));
            if (NavigationModule.NavigateToward(member, blueprint.transform.position, 2.6f, run: false, dt))
            {
                if (anim != null) anim.SetBool("Repair", true);
                member.RoleWorkTimer += dt;
                if (member.RoleWorkTimer >= 2.2f)
                {
                    member.RoleWorkTimer = 0f;
                    var _ = blueprint.StructureCraftingSystem;
                    int nextId = blueprint.GetNextRequiredIngredientId();
                    if (nextId > 0)
                    {
                        blueprint.TryAddIngredient(nextId, 1, false);
                        CombatModule.PlayFmodOneShot("event:/combat/weapons/stick/stick_dirt", blueprint.transform.position);
                    }
                    if (anim != null) anim.SetBool("Repair", false);
                }
            }
            return true;
        }

        var damaged = WorldCache.FindNearestDamagedStructure(searchOrigin, 36f);
        if (damaged != null)
        {
            member.SetModControlled(true);
            member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Builder));
            if (NavigationModule.NavigateToward(member, damaged.transform.position, 2.6f, run: false, dt))
            {
                if (anim != null) anim.SetBool("Repair", true);
                member.RoleWorkTimer += dt;
                if (member.RoleWorkTimer >= 2.5f)
                {
                    member.RoleWorkTimer = 0f;
                    damaged._currentHp = System.Math.Min(damaged._structureHp, damaged._currentHp + 30);
                    CombatModule.PlayFmodOneShot("event:/combat/weapons/stick/stick_dirt", damaged.transform.position);
                    if (anim != null) anim.SetBool("Repair", false);
                }
            }
            return true;
        }

        if (anim != null) anim.SetBool("Repair", false);
        return RoleHelpers.EscortOrHold(member, dt);
    }
}

public sealed class CookRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Cook;

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        Vector3 pos = actor.Position();
        var anim = actor._animator;

        var enemy = CombatModule.AcquireTarget(member, pos, 16f, includeAnimals: false);
        if (enemy != null)
        {
            if (anim != null) anim.SetBool("BuildFire", false);
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, enemy, dt);
            return true;
        }

        var cooker = WorldCache.FindNearestCookingSurface(pos, 40f);
        var rack = WorldCache.FindNearestDryingRack(pos, 40f, requireOpenHook: false);
        Vector3 campSpot = cooker != null
            ? cooker.transform.position
            : (rack != null ? rack.transform.position : Vector3.zero);

        if (campSpot == Vector3.zero) return RoleHelpers.EscortOrHold(member, dt);

        member.SetModControlled(true);
        member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Cook, altTool: cooker == null));

        if (NavigationModule.NavigateToward(member, campSpot, 2.4f, run: false, dt))
        {
            if (anim != null) anim.SetBool("BuildFire", true);
            member.RoleWorkTimer += dt;

            if (rack != null && rack._hookPoints != null)
            {
                for (int i = 0; i < rack._hookPoints.Count; i++)
                {
                    var hp = rack._hookPoints[i];
                    if (hp != null && hp._remainingCureTimeSeconds > 1f)
                    {
                        hp._remainingCureTimeSeconds = System.Math.Max(1f, hp._remainingCureTimeSeconds - dt * 3f);
                    }
                }
            }

            if (member.RoleWorkTimer >= 8f)
            {
                member.RoleWorkTimer = 0f;

                var openRack = WorldCache.FindNearestDryingRack(pos, 18f, requireOpenHook: true);
                if (openRack != null)
                {
                    openRack.Sons_Ai_Vail_Inventory_IVailDropTarget_TryAddItem(ItemTools.Identifiers.Fish, 1);
                }

                if (LocalPlayer.Vitals != null && LocalPlayer.Transform != null &&
                    (LocalPlayer.Transform.position - pos).sqrMagnitude < 49f)
                {
                    LocalPlayer.Vitals.GainNutrients(6f, false);
                    LocalPlayer.Vitals.Hydrate(6f, false);
                }

                foreach (var m in SquadManager.ActiveMembers)
                {
                    if (m.LiveActor != null && !m.LiveActor.IsDead() &&
                        (m.LiveActor.Position() - pos).sqrMagnitude < 100f &&
                        m.LiveActor.GetHealth() < m.LiveActor.GetMaxHealth())
                    {
                        m.LiveActor.DamageActor(-10f, true);
                    }
                }
            }
        }
        else if (anim != null)
        {
            anim.SetBool("BuildFire", false);
        }

        return true;
    }
}

public sealed class GathererRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Gatherer;

    private static readonly int[] ResourceCycle =
    {
        ItemTools.Identifiers.Stick,
        ItemTools.Identifiers.SmallRock,
        ItemTools.Identifiers.Stone,
        ItemTools.Identifiers.Bone
    };

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        Vector3 pos = actor.Position();
        var anim = actor._animator;

        var enemy = CombatModule.AcquireTarget(member, pos, 18f, includeAnimals: false);
        if (enemy != null)
        {
            if (anim != null) anim.SetBool("ClearBrush", false);
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, enemy, dt);
            return true;
        }

        var storage = WorldCache.FindNearestStorage(pos, 45f);
        if (storage == null) return RoleHelpers.EscortOrHold(member, dt);

        if (member.CarriedItemId != 0)
        {
            member.SetModControlled(true);
            member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Gatherer));
            if (NavigationModule.NavigateToward(member, storage.transform.position, 2.3f, run: false, dt))
            {
                bool deposited = false;
                for (int i = 0; i < ResourceCycle.Length; i++)
                {
                    int candidateId = ResourceCycle[(member.Record.OutfitIndex + i) % ResourceCycle.Length];
                    if (storage._itemInstanceManager.TryAddItems(candidateId, 2, false))
                    {
                        deposited = true;
                        break;
                    }
                }
                if (!deposited)
                {
                    member.RoleCooldownUntil = Time.time + 20f;
                }
                member.CarriedItemId = 0;
            }
            return true;
        }

        if (Time.time < member.RoleCooldownUntil) return RoleHelpers.EscortOrHold(member, dt);

        if (!member.HasWorkSubGoal)
        {
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            member.WorkSubGoal = storage.transform.position + new Vector3(Mathf.Cos(angle) * 12f, 0f, Mathf.Sin(angle) * 12f);
            member.HasWorkSubGoal = true;
            member.RoleWorkTimer = 0f;
        }

        member.SetModControlled(true);
        bool usePickaxe = member.Record.OutfitIndex % 2 == 1;
        member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Gatherer, altTool: usePickaxe));

        if (NavigationModule.NavigateToward(member, member.WorkSubGoal, 2.2f, run: false, dt))
        {
            if (anim != null) anim.SetBool("ClearBrush", true);
            member.RoleWorkTimer += dt;
            if (member.RoleWorkTimer >= 3.5f)
            {
                if (anim != null) anim.SetBool("ClearBrush", false);
                member.HasWorkSubGoal = false;
                member.CarriedItemId = ItemTools.Identifiers.Stick;
            }
        }
        return true;
    }
}

public sealed class MedicRoleBehavior : IRoleBehavior
{
    public SquadRole Role => SquadRole.Medic;

    public bool Tick(CompanionMember member, float dt)
    {
        if (RoleHelpers.HandleOrderOverride(member, dt)) return true;

        var actor = member.LiveActor;
        Vector3 pos = actor.Position();
        var anim = actor._animator;

        CompanionMember patient = null;
        float bestScore = float.MaxValue;

        foreach (var other in SquadManager.ActiveMembers)
        {
            if (other == member || other.Record.IsPendingRescue || other.LiveActor == null || other.LiveActor.IsDead())
                continue;

            bool downed = other.LiveActor.IsDying() ||
                          (other.RobbyComponent != null && other.RobbyComponent._injuredState == Robby.InjuredState.Injured);
            float hpRatio = other.LiveActor.GetMaxHealth() > 0f
                ? other.LiveActor.GetHealth() / other.LiveActor.GetMaxHealth()
                : 1f;

            if (!downed && hpRatio >= 0.8f) continue;

            float d = (other.LiveActor.Position() - pos).magnitude;
            if (d > 40f) continue;
            float score = downed ? d * 0.25f : d;
            if (score < bestScore)
            {
                bestScore = score;
                patient = other;
            }
        }

        if (patient != null)
        {
            member.SetModControlled(true);
            member.EnsureHandItem(SquadRoleInfo.GetWorkToolItemId(SquadRole.Medic), urgent: true);
            if (NavigationModule.NavigateToward(member, patient.LiveActor.Position(), 2.2f, run: true, dt))
            {
                if (anim != null)
                {
                    anim.SetInteger("EmoteType", 0);
                    anim.SetBool("Emote", true);
                }
                member.RoleWorkTimer += dt;
                if (member.RoleWorkTimer >= 1.8f)
                {
                    member.RoleWorkTimer = 0f;
                    CombatModule.ReviveSoldier(patient);
                    CombatModule.PlayFmodOneShot("event:/SotF Events/player sounds/Inv/Pickups/pickup_Fish", patient.LiveActor.Position());
                    if (anim != null) anim.SetBool("Emote", false);
                }
            }
            return true;
        }

        if (anim != null) anim.SetBool("Emote", false);

        member.RoleWorkTimer += dt;
        if (member.RoleWorkTimer >= 4f)
        {
            member.RoleWorkTimer = 0f;
            if (LocalPlayer.Vitals != null && LocalPlayer.Transform != null &&
                (LocalPlayer.Transform.position - pos).sqrMagnitude < 49f &&
                LocalPlayer.Vitals.GetHealth() < LocalPlayer.Vitals.GetMaxHealth())
            {
                LocalPlayer.Vitals.ApplyHealing(4f);
            }
        }

        var enemy = CombatModule.AcquireTarget(member, pos, 20f, includeAnimals: false);
        if (enemy != null)
        {
            member.SetModControlled(true);
            CombatModule.TickRangedCombat(member, enemy, dt);
            return true;
        }

        return RoleHelpers.EscortOrHold(member, dt);
    }
}
