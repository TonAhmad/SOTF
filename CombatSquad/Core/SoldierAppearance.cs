using System.Collections;
using CombatSquad.Data;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Gameplay;
using Sons.Items.Core;
using Sons.Wearable;
using Sons.Wearable.Armour;
using Sons.Wearable.Clothing;
using Sons.Wearable.Race;
using SonsSdk;
using UnityEngine;

namespace CombatSquad.Core;

public static class SoldierAppearance
{
    private const string WeaponChildName = "CombatSquad_Weapon";

    public static void ApplySoldierLoadout(VailActor actor, Robby robby, CompanionRecord rec)
    {
        if (actor == null || rec == null) return;

        try
        {
            int raceIdx = (rec.RaceIndex >= 0 ? rec.RaceIndex : System.Math.Abs(rec.UniqueId)) % 8;

            if (actor.TypeId == VailActorTypeId.PlayerRobby)
            {
                var clothing = BuildClothingForRole(rec.Role);
                GetArmourConfigForRole(rec.Role, out int preferredArmourId, out int targetSlots);

                var armourSys = actor.GetComponentInChildren<PlayerArmourSystem>(true);
                ApplyLocalPlayerModelComponents(actor, armourSys, raceIdx, clothing, preferredArmourId, targetSlots);

                if (BoltNetwork.isRunning && robby != null)
                {
                    var validArmourIds = armourSys != null
                        ? armourSys.GetCurrentArmourIds()
                        : new Il2CppStructArray<int>(0);
                    robby.SetPlayerRaceClothingAndArmour(raceIdx, clothing, validArmourIds);
                }
            }
            else
            {
                ApplyRobbyFallbackOutfit(actor, rec);
            }

            AttachWeaponProp(actor, robby, rec.Weapon, rec.Role);
        }
        catch (Exception e)
        {
            RLog.Warning($"[CombatSquad] Loadout error on {rec.Callsign}: {e.Message}");
        }
    }

    private static void ApplyLocalPlayerModelComponents(
        VailActor actor,
        PlayerArmourSystem armourSys,
        int raceIdx,
        Il2CppSystem.Collections.Generic.List<int> clothing,
        int preferredArmourId,
        int targetArmourCount)
    {
        var raceSys = actor.GetComponentInChildren<PlayerRaceSystem>(true);
        if (raceSys != null)
        {
            try
            {
                raceSys.ApplyRace((PlayerRace.Race)raceIdx);
            }
            catch (Exception e)
            {
                RLog.Warning($"[CombatSquad] ApplyRace skipped: {e.Message}");
            }
        }

        var clothSys = actor.GetComponentInChildren<PlayerClothingSystem>(true);
        if (clothSys != null && clothing != null)
        {
            try
            {
                clothSys.WearClothingList(clothing.Cast<Il2CppSystem.Collections.Generic.IEnumerable<int>>());
            }
            catch (Exception e)
            {
                RLog.Warning($"[CombatSquad] WearClothingList skipped: {e.Message}");
            }
        }

        if (armourSys != null)
        {
            ApplyArmourSafe(armourSys, preferredArmourId, targetArmourCount);
        }
    }

    private static void ApplyArmourSafe(PlayerArmourSystem armourSys, int preferredArmourId, int targetCount)
    {
        try
        {
            var slotOrder = armourSys.GetSlotOrder();
            if (slotOrder == null || slotOrder.Count == 0) return;

            for (int i = 0; i < slotOrder.Count; i++)
            {
                try
                {
                    armourSys.TryUnequipSlot(slotOrder[i], true);
                }
                catch
                {
                }
            }

            ArmourPiece piece = armourSys.GetArmourPieceById(preferredArmourId);
            if (!HasAnyRenderable(piece))
            {
                piece = FindFirstValidArmourPiece(armourSys);
            }

            if (piece == null)
            {
                return;
            }

            int equipped = 0;
            for (int i = 0; i < slotOrder.Count && equipped < targetCount; i++)
            {
                var slot = slotOrder[i];
                if (!IsSlotSupported(piece, slot))
                {
                    continue;
                }

                try
                {
                    if (armourSys.EquipToSlot(piece, slot))
                    {
                        equipped++;
                    }
                }
                catch
                {
                }
            }
        }
        catch (Exception e)
        {
            RLog.Warning($"[CombatSquad] Armour setup skipped: {e.Message}");
        }
    }

    private static bool HasAnyRenderable(ArmourPiece piece)
    {
        if (piece == null) return false;
        if (piece._renderable != null) return true;
        var slots = piece._allowedInSlots;
        if (slots == null) return false;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Renderable != null) return true;
        }
        return false;
    }

    private static bool IsSlotSupported(ArmourPiece piece, WearableSlots slot)
    {
        if (piece == null) return false;
        var slots = piece._allowedInSlots;
        if (slots == null || slots.Count == 0) return piece._renderable != null;

        for (int i = 0; i < slots.Count; i++)
        {
            var entry = slots[i];
            if (entry.Slot == slot && (entry.Renderable != null || piece._renderable != null))
            {
                return true;
            }
        }
        return false;
    }

    private static ArmourPiece FindFirstValidArmourPiece(PlayerArmourSystem armourSys)
    {
        var list = armourSys._armourPieces;
        if (list == null) return null;

        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            if (HasAnyRenderable(p))
            {
                return p;
            }
        }
        return null;
    }

    private static void ApplyRobbyFallbackOutfit(VailActor actor, CompanionRecord rec)
    {
        var variations = actor._actorVariations;
        if (variations == null || variations._outfits == null || variations._outfits.Count == 0) return;

        int targetIdx = rec.Role switch
        {
            SquadRole.Soldier or SquadRole.Guard or SquadRole.Medic => 0,
            SquadRole.Hunter => variations._outfits.Count > 3 ? 3 : 0,
            SquadRole.Builder => variations._outfits.Count > 7 ? 7 : 0,
            SquadRole.Cook => variations._outfits.Count > 4 ? 4 : 0,
            SquadRole.Gatherer => variations._outfits.Count > 5 ? 5 : 0,
            _ => System.Math.Abs(rec.OutfitIndex) % variations._outfits.Count
        };

        actor.SetOutfitIndex(targetIdx);
    }

    private static Il2CppSystem.Collections.Generic.List<int> BuildClothingForRole(SquadRole role)
    {
        var list = new Il2CppSystem.Collections.Generic.List<int>();
        int jacket = role switch
        {
            SquadRole.Soldier => ItemTools.Identifiers.TacticalJacket,
            SquadRole.Guard => ItemTools.Identifiers.TacticalJacket,
            SquadRole.Hunter => ItemTools.Identifiers.LeatherJacket,
            SquadRole.Builder => ItemTools.Identifiers.OldJacket,
            SquadRole.Cook => ItemTools.Identifiers.Hoodie,
            SquadRole.Gatherer => ItemTools.Identifiers.PuffyJacket,
            SquadRole.Medic => ItemTools.Identifiers.Wetsuit,
            _ => ItemTools.Identifiers.TacticalJacket
        };

        list.Add(jacket);
        list.Add(ItemTools.Identifiers.TacticalPants);
        list.Add(ItemTools.Identifiers.TacticalBoots);
        return list;
    }

    private static void GetArmourConfigForRole(SquadRole role, out int armourId, out int slots)
    {
        switch (role)
        {
            case SquadRole.Guard:
                armourId = ItemTools.Identifiers.TechArmour;
                slots = 8;
                break;
            case SquadRole.Soldier:
                armourId = ItemTools.Identifiers.TechArmour;
                slots = 4;
                break;
            case SquadRole.Medic:
                armourId = ItemTools.Identifiers.TechArmour;
                slots = 4;
                break;
            case SquadRole.Hunter:
                armourId = ItemTools.Identifiers.DeerHideArmour;
                slots = 4;
                break;
            case SquadRole.Builder:
                armourId = ItemTools.Identifiers.BoneArmour;
                slots = 4;
                break;
            case SquadRole.Gatherer:
                armourId = ItemTools.Identifiers.DeerHideArmour;
                slots = 2;
                break;
            case SquadRole.Cook:
                armourId = ItemTools.Identifiers.LeafArmour;
                slots = 2;
                break;
            default:
                armourId = ItemTools.Identifiers.TechArmour;
                slots = 4;
                break;
        }
    }

    public static void AttachWeaponProp(VailActor actor, Robby robby, WeaponStyle style, SquadRole role)
    {
        var spec = SquadRoleInfo.GetWeaponSpec(style, role);
        AttachItemProp(actor, robby, spec.ItemId);
    }

    public static void AttachItemProp(VailActor actor, Robby robby, int itemId)
    {
        if (actor == null || itemId <= 0) return;

        var hand = FindRightHandTransform(actor, robby);
        if (hand == null) return;

        for (int i = hand.childCount - 1; i >= 0; i--)
        {
            var child = hand.GetChild(i);
            if (child != null && child.name == WeaponChildName)
            {
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        ItemRenderable sourceRenderable = FindWeaponSourceRenderable(itemId);
        if (sourceRenderable == null) return;

        if (robby != null && robby._axeHeld != null)
        {
            robby._axeHeld.SetActive(false);
        }

        var propGo = new GameObject(WeaponChildName);
        propGo.layer = 0;
        propGo.transform.SetParent(hand, false);
        GetItemPose(itemId, out var localPos, out var localEuler);
        propGo.transform.localPosition = localPos;
        propGo.transform.localRotation = Quaternion.Euler(localEuler);
        propGo.transform.localScale = Vector3.one;

        var tempHolder = new GameObject("CombatSquad_WeaponHolder");
        tempHolder.SetActive(false);
        try
        {
            var clonedRenderableGo = UnityEngine.Object.Instantiate(sourceRenderable.gameObject, tempHolder.transform, false);
            var renderable = clonedRenderableGo.GetComponent<ItemRenderable>();
            if (renderable != null)
            {
                renderable._useSheenMaterial = false;
                renderable._createRenderableAsChild = true;
                renderable._removeCollider = true;
                renderable._addRigidBody = false;
                renderable._applyScale = false;
                renderable._applyLayerToRoot = true;
                renderable._applyLayerToChildren = true;
            }
            clonedRenderableGo.layer = 0;
            clonedRenderableGo.transform.SetParent(propGo.transform, false);
            clonedRenderableGo.transform.localPosition = Vector3.zero;
            clonedRenderableGo.transform.localRotation = Quaternion.identity;
            clonedRenderableGo.transform.localScale = Vector3.one;
            clonedRenderableGo.SetActive(true);
        }
        finally
        {
            UnityEngine.Object.Destroy(tempHolder);
        }

        propGo.SetActive(true);
        FitLoadedItemRoutine(propGo, itemId).RunCoro();
    }

    public static Vector3 GetWeaponMuzzlePosition(VailActor actor, Robby robby, Vector3 aimDir)
    {
        Vector3 dir = aimDir.sqrMagnitude > 0.001f ? aimDir.normalized : Vector3.forward;
        var hand = FindRightHandTransform(actor, robby);
        if (hand != null)
        {
            return hand.position + Vector3.up * 0.25f + dir * 0.45f;
        }
        return actor != null ? actor.Position() + Vector3.up * 1.38f + dir * 0.65f : Vector3.zero;
    }

    private static ItemRenderable FindWeaponSourceRenderable(int itemId)
    {
        var heldPrefab = ItemTools.GetHeldPrefab(itemId);
        if (heldPrefab != null)
        {
            var heldRenderable = heldPrefab.GetComponentInChildren<ItemRenderable>(true);
            if (heldRenderable != null) return heldRenderable;
        }

        var pickupPrefab = ItemTools.GetPickupPrefab(itemId);
        if (pickupPrefab != null)
        {
            var pickupComp = pickupPrefab.GetComponent<PickUp>();
            if (pickupComp != null && pickupComp._itemRenderable != null) return pickupComp._itemRenderable;
        }

        return null;
    }

    private static IEnumerator FitLoadedItemRoutine(GameObject propGo, int itemId)
    {
        float deadline = Time.time + 4.0f;
        while (Time.time < deadline)
        {
            if (propGo == null) yield break;

            var filters = propGo.GetComponentsInChildren<MeshFilter>(true);
            if (filters != null && HasValidMesh(filters))
            {
                StripPhysicsAndGlint(propGo);
                SetLayerRecursive(propGo.transform, 0);

                float worldMaxExtent = ComputeWorldExtent(propGo.transform, filters);
                float targetMeters = GetTargetItemLengthMeters(itemId);
                if (worldMaxExtent > 0.01f)
                {
                    float factor = System.Math.Clamp(targetMeters / worldMaxExtent, 0.25f, 8.0f);
                    propGo.transform.localScale = propGo.transform.localScale * factor;
                }
                yield break;
            }

            yield return new WaitForSeconds(0.1f);
        }
    }

    private static bool HasValidMesh(Il2CppArrayBase<MeshFilter> filters)
    {
        for (int i = 0; i < filters.Length; i++)
        {
            if (filters[i] != null && filters[i].sharedMesh != null) return true;
        }
        return false;
    }

    private static float ComputeWorldExtent(Transform root, Il2CppArrayBase<MeshFilter> filters)
    {
        Bounds worldBounds = new Bounds(root.position, Vector3.zero);
        bool init = false;

        for (int i = 0; i < filters.Length; i++)
        {
            var mf = filters[i];
            if (mf == null || mf.sharedMesh == null) continue;

            var b = mf.sharedMesh.bounds;
            var c = b.center;
            var e = b.extents;
            var tr = mf.transform;

            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 wp = tr.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                if (!init)
                {
                    worldBounds = new Bounds(wp, Vector3.zero);
                    init = true;
                }
                else
                {
                    worldBounds.Encapsulate(wp);
                }
            }
        }

        if (!init) return 0f;
        var szVec = worldBounds.size;
        return System.Math.Max(szVec.x, System.Math.Max(szVec.y, szVec.z));
    }

    private static float GetTargetItemLengthMeters(int itemId)
    {
        if (itemId == ItemTools.Identifiers.Rifle) return 1.02f;
        if (itemId == ItemTools.Identifiers.ShotgunPumpAction) return 0.95f;
        if (itemId == ItemTools.Identifiers.CompactPistol) return 0.26f;
        if (itemId == ItemTools.Identifiers.Crossbow) return 0.78f;
        if (itemId == ItemTools.Identifiers.TacticalBow) return 1.15f;
        if (itemId == ItemTools.Identifiers.RepairTool) return 0.42f;
        if (itemId == ItemTools.Identifiers.TacticalAxe) return 0.58f;
        if (itemId == ItemTools.Identifiers.ModernAxe) return 0.68f;
        if (itemId == ItemTools.Identifiers.Pickaxe) return 0.75f;
        if (itemId == ItemTools.Identifiers.Shovel) return 1.08f;
        if (itemId == ItemTools.Identifiers.CookingPot) return 0.34f;
        if (itemId == ItemTools.Identifiers.Torch) return 0.55f;
        if (itemId == ItemTools.Identifiers.HealthMixPlus || itemId == ItemTools.Identifiers.HealthMix) return 0.24f;
        if (itemId == ItemTools.Identifiers.CombatKnife) return 0.32f;
        return 0.65f;
    }

    private static void SetLayerRecursive(Transform tr, int layer)
    {
        if (tr == null) return;
        tr.gameObject.layer = layer;
        for (int i = 0; i < tr.childCount; i++)
        {
            SetLayerRecursive(tr.GetChild(i), layer);
        }
    }

    private static void GetItemPose(int itemId, out Vector3 localPos, out Vector3 localEuler)
    {
        if (itemId == ItemTools.Identifiers.Rifle || itemId == ItemTools.Identifiers.ShotgunPumpAction)
        {
            localPos = new Vector3(0.03f, 0.04f, 0.03f);
            localEuler = new Vector3(72f, 0f, 90f);
            return;
        }

        if (itemId == ItemTools.Identifiers.CompactPistol)
        {
            localPos = new Vector3(0.03f, 0.03f, 0.02f);
            localEuler = new Vector3(78f, 0f, 90f);
            return;
        }

        if (itemId == ItemTools.Identifiers.Crossbow)
        {
            localPos = new Vector3(0.04f, 0.04f, 0.03f);
            localEuler = new Vector3(72f, 0f, 90f);
            return;
        }

        if (itemId == ItemTools.Identifiers.TacticalBow)
        {
            localPos = new Vector3(0.02f, 0.02f, 0.0f);
            localEuler = new Vector3(12f, 0f, 90f);
            return;
        }

        if (itemId == ItemTools.Identifiers.CookingPot ||
            itemId == ItemTools.Identifiers.HealthMixPlus ||
            itemId == ItemTools.Identifiers.HealthMix)
        {
            localPos = new Vector3(0.03f, 0.03f, 0.02f);
            localEuler = new Vector3(0f, 0f, 0f);
            return;
        }

        localPos = new Vector3(0.03f, 0.04f, 0.02f);
        localEuler = new Vector3(76f, 0f, 90f);
    }

    private static Transform FindRightHandTransform(VailActor actor, Robby robby)
    {
        if (robby != null && robby._robbyRightHand != null) return robby._robbyRightHand;
        if (actor._animator != null)
        {
            var bone = actor._animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (bone != null) return bone;
        }

        var transforms = actor.GetComponentsInChildren<Transform>(true);
        if (transforms != null)
        {
            for (int i = 0; i < transforms.Length; i++)
            {
                var tr = transforms[i];
                if (tr != null && (tr.name.Contains("R_hand") || tr.name.Contains("RightHand")))
                {
                    return tr;
                }
            }
        }
        return null;
    }

    private static void StripPhysicsAndGlint(GameObject root)
    {
        var colliders = root.GetComponentsInChildren<Collider>(true);
        if (colliders != null)
        {
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null) UnityEngine.Object.Destroy(colliders[i]);
            }
        }

        var bodies = root.GetComponentsInChildren<Rigidbody>(true);
        if (bodies != null)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] != null) UnityEngine.Object.Destroy(bodies[i]);
            }
        }

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers != null)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                var mats = r.materials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && mats[m].HasProperty("_range"))
                    {
                        mats[m].SetFloat("_range", 0f);
                    }
                }
            }
        }
    }
}
