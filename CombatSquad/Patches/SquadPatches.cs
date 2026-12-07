using CombatSquad.Core;
using Construction;
using HarmonyLib;
using Sons.Ai.Vail;
using Sons.Crafting.Structures;
using Sons.Gameplay;
using Sons.Weapon;
using TheForest.World;

namespace CombatSquad.Patches;

[HarmonyPatch(typeof(VailActorPools), nameof(VailActorPools.GetMaxActive))]
internal static class PatchPoolMaxActive
{
    private static void Postfix(VailActorTypeId typeId, ref int __result)
    {
        if ((typeId == VailActorTypeId.Robby || typeId == VailActorTypeId.PlayerRobby) && __result < 10)
        {
            __result = 10;
        }
    }
}

[HarmonyPatch(typeof(VailActorPools), nameof(VailActorPools.CreateActorPools))]
internal static class PatchCreateActorPools
{
    private static void Postfix(VailActorPools __instance)
    {
        SquadManager.EnsureRobbyPoolCapacity(__instance);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.ChooseNextAction))]
internal static class PatchVailChooseNextAction
{
    private static bool Prefix(VailActor __instance, ref bool __result)
    {
        if (__instance == null || __instance.IsDead()) return true;
        if (SquadManager.IsActorModControlled(__instance.Pointer))
        {
            __result = false;
            return false;
        }
        return true;
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.PerformAction))]
internal static class PatchVailPerformAction
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null || __instance.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.UpdateActiveAction))]
internal static class PatchVailUpdateActiveAction
{
    private static bool Prefix(VailActor __instance, ref bool __result)
    {
        if (__instance == null || __instance.IsDead()) return true;
        if (SquadManager.IsActorModControlled(__instance.Pointer))
        {
            __result = false;
            return false;
        }
        return true;
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.UpdatePathMove))]
internal static class PatchVailUpdatePathMove
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null || __instance.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.SetPathGoalRotation))]
internal static class PatchVailSetPathGoalRotation
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null || __instance.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.UpdateAnimatorParamBlends))]
internal static class PatchVailUpdateAnimatorParamBlends
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null || __instance.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.UpdateAnimationVars))]
internal static class PatchRobbyUpdateAnimationVars
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null || __instance._actor.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance._actor.Pointer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.ServerUpdateOrders))]
internal static class PatchRobbyServerUpdateOrders
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null || __instance._actor.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance._actor.Pointer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.ServerUpdateWaitingForOrders))]
internal static class PatchRobbyServerUpdateWaitingForOrders
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null || __instance._actor.IsDead()) return true;
        return !SquadManager.IsActorModControlled(__instance._actor.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.IsValidStimuli))]
internal static class PatchVailValidStimuli
{
    private static void Postfix(VailActor __instance, IStimuli stimuli, ref bool __result)
    {
        if (!__result || __instance == null || stimuli == null) return;
        if (__instance.ClassId != VailActorClassId.Other) return;

        var mono = stimuli.TryCast<MonoBehaviourStimuli>();
        if (mono != null && mono.ParentActor != null && SquadManager.IsFriendlyActor(mono.ParentActor))
        {
            __result = false;
        }
    }
}

// --- Peaceful, Invulnerable Builder Protections ---

[HarmonyPatch(typeof(VailActor), nameof(VailActor.DamageActor))]
internal static class PatchBuilderDamageActor
{
    private static bool Prefix(VailActor __instance, float damage, ref bool __result)
    {
        if (__instance == null || damage <= 0f) return true;
        if (SquadManager.IsInvulnerableBuilder(__instance.Pointer))
        {
            __result = false;
            return false;
        }
        return true;
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.ReceivedDamage))]
internal static class PatchBuilderReceivedDamage
{
    private static bool Prefix(VailActor __instance, float amount)
    {
        if (__instance == null || amount <= 0f) return true;
        return !SquadManager.IsInvulnerableBuilder(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.HandleKnockBack))]
internal static class PatchBuilderHandleKnockBack
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null) return true;
        return !SquadManager.IsInvulnerableBuilder(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.OnEnterDying))]
internal static class PatchBuilderEnterDying
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null) return true;
        return !SquadManager.IsInvulnerableBuilder(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.ForceDeath))]
internal static class PatchBuilderForceDeath
{
    private static bool Prefix(VailActor __instance)
    {
        if (__instance == null) return true;
        return !SquadManager.IsInvulnerableBuilder(__instance.Pointer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.SetInjuredState))]
internal static class PatchBuilderInjuredState
{
    private static bool Prefix(Robby __instance, Robby.InjuredState newState)
    {
        if (__instance == null || __instance._actor == null || newState == Robby.InjuredState.None) return true;
        return !SquadManager.IsInvulnerableBuilder(__instance._actor.Pointer);
    }
}

// --- Last Slept Base Tracking ---

[HarmonyPatch(typeof(SleepingManager), nameof(SleepingManager.OnWakeUp))]
internal static class PatchSleepingWakeUp
{
    private static void Postfix() => BaseAnchorTracker.OnPlayerSlept();
}

[HarmonyPatch(typeof(SleepingManager), nameof(SleepingManager.DoSleep))]
internal static class PatchSleepingDoSleep
{
    private static void Postfix() => BaseAnchorTracker.OnPlayerSlept();
}

// --- Recruitment Help-Up & Kelvin Notepad Isolation ---

[HarmonyPatch(typeof(Robby), nameof(Robby.ServerHelpUp))]
internal static class PatchRobbyHelpUp
{
    private static void Postfix(Robby __instance, UnityEngine.Transform helpingPlayer)
    {
        if (BoltNetwork.isClient) return;
        SquadManager.OnRobbyHelpedUp(__instance, helpingPlayer);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.CheckInteractConditions))]
internal static class PatchRobbyCheckInteract
{
    private static bool Prefix(Robby __instance, ref bool __result)
    {
        if (__instance == null || __instance._actor == null) return true;
        if (!SquadManager.IsRecruitedSquadSoldier(__instance._actor.UniqueId)) return true;

        if (__instance._shoulderTap != null) __instance._shoulderTap.EnableShoulderTap(false);
        __result = false;
        return false;
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.UpdateShoulderTap))]
internal static class PatchRobbyShoulderTap
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null) return true;
        if (!SquadManager.IsRecruitedSquadSoldier(__instance._actor.UniqueId)) return true;

        if (__instance._shoulderTap != null) __instance._shoulderTap.EnableShoulderTap(false);
        return false;
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.OnGrabEnter))]
internal static class PatchRobbyGrabEnter
{
    private static bool Prefix(Robby __instance)
    {
        if (__instance == null || __instance._actor == null) return true;
        return !SquadManager.IsRecruitedSquadSoldier(__instance._actor.UniqueId);
    }
}

[HarmonyPatch(typeof(ShoulderTapActor), nameof(ShoulderTapActor.CanShoulderTap))]
internal static class PatchShoulderTapCanTap
{
    private static bool Prefix(ShoulderTapActor __instance, ref bool __result)
    {
        if (__instance == null || __instance._vailActor == null) return true;
        if (!SquadManager.IsRecruitedSquadSoldier(__instance._vailActor.UniqueId)) return true;

        __result = false;
        return false;
    }
}

// --- Blueprints, Repairs & Doors WorldCache ---

[HarmonyPatch(typeof(StructureCraftingNode), nameof(StructureCraftingNode.Start))]
internal static class PatchBlueprintStart
{
    private static void Postfix(StructureCraftingNode __instance) => WorldCache.RegisterBlueprint(__instance);
}

[HarmonyPatch(typeof(StructureCraftingSystem), nameof(StructureCraftingSystem.PlaceStructureNode))]
internal static class PatchPlaceStructureNode
{
    private static void Postfix() => WorldCache.RefreshBlueprintsNow();
}

[HarmonyPatch(typeof(ScrewStructureDestruction), nameof(ScrewStructureDestruction.Awake))]
internal static class PatchDestructibleAwake
{
    private static void Postfix(ScrewStructureDestruction __instance) => WorldCache.RegisterDestructible(__instance);
}

[HarmonyPatch(typeof(DefensiveWallGateStructure), nameof(DefensiveWallGateStructure.Awake))]
internal static class PatchWallGateAwake
{
    private static void Postfix(DefensiveWallGateStructure __instance) => WorldCache.RegisterWallGateFromStructure(__instance);
}

[HarmonyPatch(typeof(DefensiveWallGateStructure), nameof(DefensiveWallGateStructure.OnPostLoad))]
internal static class PatchWallGatePostLoad
{
    private static void Postfix(DefensiveWallGateStructure __instance) => WorldCache.RegisterWallGateFromStructure(__instance);
}

[HarmonyPatch(typeof(DoorStructure), nameof(DoorStructure.OnPostLoad))]
internal static class PatchDoorStructurePostLoad
{
    private static void Postfix(DoorStructure __instance) => WorldCache.RegisterDoorStructure(__instance);
}

[HarmonyPatch(typeof(DoorStructure), nameof(DoorStructure.OnElementsChanged))]
internal static class PatchDoorStructureChanged
{
    private static void Postfix(DoorStructure __instance) => WorldCache.RegisterDoorStructure(__instance);
}

[HarmonyPatch(typeof(AutomatedDoorSystem), nameof(AutomatedDoorSystem.Awake))]
internal static class PatchAutomatedDoorAwake
{
    private static void Postfix(AutomatedDoorSystem __instance) => WorldCache.RegisterAutomatedDoor(__instance);
}
