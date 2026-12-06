using CombatSquad.Core;
using CombatSquad.Network;
using Construction;
using HarmonyLib;
using RedLoader.Utils;
using Sons.Ai.Vail;
using Sons.Crafting.Structures;
using Sons.Gameplay;
using Sons.Gameplay.Cooking;
using Sons.Inventory;
using Sons.Weapon;
using TheForest.Utils;
using TheForest.World;
using UnityEngine;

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

[HarmonyPatch(typeof(FlareWeaponController), nameof(FlareWeaponController.FireWeapon))]
internal static class PatchFlareThrow
{
    private static float _lastLocalTriggerTime = -10f;

    private static void Postfix(FlareWeaponController __instance)
    {
        if (LoaderEnvironment.IsDedicatedServer) return;
        if (!LocalPlayer.IsInWorld || LocalPlayer.Transform == null) return;
        if (__instance == null || !__instance.transform.IsChildOf(LocalPlayer.Transform)) return;
        if (!__instance._isLit && !__instance.IsBurning) return;
        if (Time.time - _lastLocalTriggerTime < 1.5f) return;

        _lastLocalTriggerTime = Time.time;
        SquadNet.Event.RequestRecruit(LocalPlayer.Transform.position);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.ServerHelpUp))]
internal static class PatchRobbyHelpUp
{
    private static void Postfix(Robby __instance, Transform helpingPlayer)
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

[HarmonyPatch(typeof(StructureCraftingNode), nameof(StructureCraftingNode.Start))]
internal static class PatchBlueprintStart
{
    private static void Postfix(StructureCraftingNode __instance) => WorldCache.RegisterBlueprint(__instance);
}

[HarmonyPatch(typeof(StructureStorage), nameof(StructureStorage.Awake))]
internal static class PatchStorageAwake
{
    private static void Postfix(StructureStorage __instance) => WorldCache.RegisterStorage(__instance);
}

[HarmonyPatch(typeof(DryingRackScrewStructure), nameof(DryingRackScrewStructure.Awake))]
internal static class PatchDryingRackAwake
{
    private static void Postfix(DryingRackScrewStructure __instance) => WorldCache.RegisterDryingRack(__instance);
}

[HarmonyPatch(typeof(CookingSurface), nameof(CookingSurface.Awake))]
internal static class PatchCookingSurfaceAwake
{
    private static void Postfix(CookingSurface __instance) => WorldCache.RegisterCookingSurface(__instance);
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
