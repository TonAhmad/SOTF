using Construction;
using Sons.Ai.Vail;
using TheForest.Utils;
using TheForest.World;
using UnityEngine;

namespace CombatSquad.Core;

public static class DoorController
{
    private const float WallGateOpenRangeSqr = 3.4f * 3.4f;
    private const float DoorStructureOpenRangeSqr = 3.0f * 3.0f;
    private const float AutoDoorOpenRangeSqr = 3.5f * 3.5f;
    private const float GenericDoorOpenRangeSqr = 3.5f * 3.5f;
    private const float AutoCloseDelaySeconds = 4.5f;
    private const float KeepOpenRadiusSqr = 3.8f * 3.8f;

    private static readonly Dictionary<int, (DefensiveWallGateControl Gate, float CloseAt)> SquadOpenedGates = new();
    private static readonly Dictionary<int, float> LastDoorPushTime = new();

    public static void Reset()
    {
        SquadOpenedGates.Clear();
        LastDoorPushTime.Clear();
    }

    public static bool TryOpenNearbyDoors(
        CompanionMember member,
        Vector3 moveDir,
        bool widerSearch = false,
        bool allowOuterGates = true)
    {
        if (member?.LiveActor == null) return false;

        Vector3 pos = member.LiveActor.Position();
        Vector3 dir = moveDir.sqrMagnitude > 0.01f ? moveDir.normalized : member.LiveActor.transform.forward;
        bool interacted = false;

        float wallRangeSqr = widerSearch ? 4.8f * 4.8f : WallGateOpenRangeSqr;
        float structRangeSqr = widerSearch ? 4.2f * 4.2f : DoorStructureOpenRangeSqr;

        // 1. Player-built Defensive Wall Palisade Gates (only if soldier is not base-anchored)
        if (allowOuterGates)
        {
            for (int i = WorldCache.WallGates.Count - 1; i >= 0; i--)
            {
                var gate = WorldCache.WallGates[i];
                if (gate == null)
                {
                    WorldCache.WallGates.RemoveAt(i);
                    continue;
                }
                if (!gate.gameObject.activeInHierarchy) continue;

                Vector3 gatePos = gate.transform.position;
                if (FlatDistSqr(pos, gatePos) > wallRangeSqr) continue;

                if (gate.IsOpen)
                {
                    if (SquadOpenedGates.ContainsKey(gate.GetInstanceID()))
                    {
                        SquadOpenedGates[gate.GetInstanceID()] = (gate, Time.time + AutoCloseDelaySeconds);
                    }
                    continue;
                }

                if (gate.State == DefensiveWallGateControl.States.Idle)
                {
                    gate.OpenGate();
                    DefensiveWallGateInteraction.MpSync(gate);
                    SquadOpenedGates[gate.GetInstanceID()] = (gate, Time.time + AutoCloseDelaySeconds);
                    member.PushDoorUntil = Time.time + 0.70f;
                    interacted = true;
                }
            }
        }

        // 2. Player-built Log Cabin DoorStructures (physics hinge doors)
        for (int i = WorldCache.DoorStructures.Count - 1; i >= 0; i--)
        {
            var door = WorldCache.DoorStructures[i];
            if (door == null)
            {
                WorldCache.DoorStructures.RemoveAt(i);
                continue;
            }
            if (!door.gameObject.activeInHierarchy) continue;

            if (FlatDistSqr(pos, door.transform.position) > structRangeSqr) continue;

            // Player-built cabin doors may have a player lock bar on the inside; still honor _isLocked only if explicitly locked
            if (door.IsLocked() || door._isLocked) continue;

            if (door._cutEnabled)
            {
                door.LockedDoorNavMeshCut(false);
            }

            if (PushDoorPhysicsRoot(door.gameObject, pos, dir))
            {
                member.PushDoorUntil = Time.time + 0.65f;
                interacted = true;
            }
        }

        // 3. Automated Bunker / Facility Doors
        for (int i = WorldCache.AutomatedDoors.Count - 1; i >= 0; i--)
        {
            var autoDoor = WorldCache.AutomatedDoors[i];
            if (autoDoor == null)
            {
                WorldCache.AutomatedDoors.RemoveAt(i);
                continue;
            }
            if (!autoDoor.gameObject.activeInHierarchy) continue;
            if (FlatDistSqr(pos, autoDoor.transform.position) > AutoDoorOpenRangeSqr) continue;

            if (!autoDoor._locked && autoDoor._state == AutomatedDoorSystem.State.Closed)
            {
                autoDoor.StartOpening();
                member.PushDoorUntil = Time.time + 0.65f;
                interacted = true;
            }
        }

        // 4. Generic World / Double Doors
        for (int i = WorldCache.GenericDoors.Count - 1; i >= 0; i--)
        {
            var gDoor = WorldCache.GenericDoors[i];
            if (gDoor == null)
            {
                WorldCache.GenericDoors.RemoveAt(i);
                continue;
            }
            if (!gDoor.gameObject.activeInHierarchy) continue;
            if (FlatDistSqr(pos, gDoor.transform.position) > GenericDoorOpenRangeSqr) continue;

            if (!gDoor.ShouldOpen)
            {
                gDoor.OpenDoor();
                member.PushDoorUntil = Time.time + 0.65f;
                interacted = true;
            }
        }

        // 5. Throttled OverlapSphere fallback to catch uncached swinging doors, shutters, or newly placed gates
        if (!interacted && Time.time >= member.NextDoorProbeTime)
        {
            member.NextDoorProbeTime = Time.time + 0.35f;
            if (ProbePhysicsDoorsAhead(member, pos, dir, allowOuterGates))
            {
                interacted = true;
            }
        }

        return interacted;
    }

    public static void TickAutoCloseGates()
    {
        if (SquadOpenedGates.Count == 0) return;

        var keys = new List<int>(SquadOpenedGates.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            int id = keys[i];
            var entry = SquadOpenedGates[id];
            var gate = entry.Gate;

            if (gate == null || !gate.gameObject.activeInHierarchy)
            {
                SquadOpenedGates.Remove(id);
                continue;
            }

            if (!gate.IsOpen)
            {
                if (gate.State == DefensiveWallGateControl.States.Idle)
                {
                    SquadOpenedGates.Remove(id);
                }
                continue;
            }

            if (Time.time < entry.CloseAt) continue;

            Vector3 gatePos = gate.transform.position;
            if (IsAnyUnitNear(gatePos))
            {
                SquadOpenedGates[id] = (gate, Time.time + 2.0f);
                continue;
            }

            if (gate.State == DefensiveWallGateControl.States.Idle)
            {
                gate.CloseGate();
                DefensiveWallGateInteraction.MpSync(gate);
                SquadOpenedGates.Remove(id);
            }
        }
    }

    private static bool ProbePhysicsDoorsAhead(CompanionMember member, Vector3 pos, Vector3 dir, bool allowOuterGates)
    {
        Vector3 probePos = pos + dir * 1.4f + Vector3.up * 1.0f;
        var cols = Physics.OverlapSphere(probePos, 1.5f, ~0, QueryTriggerInteraction.Collide);
        if (cols == null) return false;

        bool openedAny = false;
        for (int i = 0; i < cols.Length; i++)
        {
            var col = cols[i];
            if (col == null) continue;
            if (col.GetComponentInParent<VailActor>() != null) continue;

            var wallGate = col.GetComponentInParent<DefensiveWallGateControl>();
            if (wallGate != null)
            {
                WorldCache.RegisterWallGate(wallGate);
                if (allowOuterGates && !wallGate.IsOpen && wallGate.State == DefensiveWallGateControl.States.Idle)
                {
                    wallGate.OpenGate();
                    DefensiveWallGateInteraction.MpSync(wallGate);
                    SquadOpenedGates[wallGate.GetInstanceID()] = (wallGate, Time.time + AutoCloseDelaySeconds);
                    member.PushDoorUntil = Time.time + 0.70f;
                    openedAny = true;
                }
                continue;
            }

            var doorStruct = col.GetComponentInParent<DoorStructure>();
            if (doorStruct != null)
            {
                WorldCache.RegisterDoorStructure(doorStruct);
                if (!doorStruct.IsLocked() && !doorStruct._isLocked)
                {
                    if (doorStruct._cutEnabled) doorStruct.LockedDoorNavMeshCut(false);
                    if (PushDoorPhysicsRoot(doorStruct.gameObject, pos, dir))
                    {
                        member.PushDoorUntil = Time.time + 0.65f;
                        openedAny = true;
                    }
                }
                continue;
            }

            var autoDoor = col.GetComponentInParent<AutomatedDoorSystem>();
            if (autoDoor != null)
            {
                WorldCache.RegisterAutomatedDoor(autoDoor);
                if (!autoDoor._locked && autoDoor._state == AutomatedDoorSystem.State.Closed)
                {
                    autoDoor.StartOpening();
                    member.PushDoorUntil = Time.time + 0.65f;
                    openedAny = true;
                }
                continue;
            }

            var genericDoor = col.GetComponentInParent<DoorGeneric>();
            if (genericDoor != null)
            {
                WorldCache.RegisterGenericDoor(genericDoor);
                if (!genericDoor.ShouldOpen)
                {
                    genericDoor.OpenDoor();
                    member.PushDoorUntil = Time.time + 0.65f;
                    openedAny = true;
                }
                continue;
            }

            var shutter = col.GetComponentInParent<ShutterControl>();
            if (shutter != null && !shutter.IsOpen && shutter.State == ShutterControl.States.Idle)
            {
                shutter.ToggleShutter();
                member.PushDoorUntil = Time.time + 0.55f;
                openedAny = true;
                continue;
            }

            var hinge = col.GetComponentInParent<HingeJoint>();
            if (hinge != null && PushDoorPhysicsRoot(hinge.gameObject, pos, dir))
            {
                member.PushDoorUntil = Time.time + 0.65f;
                openedAny = true;
            }
        }

        return openedAny;
    }

    private static bool PushDoorPhysicsRoot(GameObject doorRoot, Vector3 actorPos, Vector3 moveDir)
    {
        if (doorRoot == null) return false;

        Rigidbody targetRb = null;
        var hinges = doorRoot.GetComponentsInChildren<HingeJoint>(true);
        if (hinges != null)
        {
            for (int i = 0; i < hinges.Length; i++)
            {
                if (hinges[i] == null) continue;
                var rb = hinges[i].GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic)
                {
                    targetRb = rb;
                    break;
                }
            }
        }

        if (targetRb == null)
        {
            var bodies = doorRoot.GetComponentsInChildren<Rigidbody>(true);
            if (bodies != null)
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    if (bodies[i] != null && !bodies[i].isKinematic)
                    {
                        targetRb = bodies[i];
                        break;
                    }
                }
            }
        }

        if (targetRb == null) return false;

        int rbId = targetRb.GetInstanceID();
        if (LastDoorPushTime.TryGetValue(rbId, out float nextPush) && Time.time < nextPush)
        {
            return false;
        }
        LastDoorPushTime[rbId] = Time.time + 0.45f;

        Vector3 away = targetRb.transform.position - actorPos;
        away.y = 0f;
        Vector3 pushDir = away.sqrMagnitude > 0.04f ? away.normalized : moveDir;
        pushDir.y = 0f;
        if (pushDir.sqrMagnitude < 0.01f) pushDir = Vector3.forward;

        targetRb.AddForce(pushDir.normalized * 14f, ForceMode.Impulse);
        return true;
    }

    private static bool IsAnyUnitNear(Vector3 pos)
    {
        if (LocalPlayer.Transform != null && FlatDistSqr(LocalPlayer.Transform.position, pos) <= KeepOpenRadiusSqr)
            return true;

        if (PlayerTracker.Instance?.AllPlayers != null)
        {
            var players = PlayerTracker.Instance.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p != null && FlatDistSqr(p.transform.position, pos) <= KeepOpenRadiusSqr)
                    return true;
            }
        }

        var members = SquadManager.ActiveMembers;
        for (int i = 0; i < members.Count; i++)
        {
            var a = members[i].LiveActor;
            if (a != null && !a.IsDead() && FlatDistSqr(a.Position(), pos) <= KeepOpenRadiusSqr)
                return true;
        }

        return false;
    }

    private static float FlatDistSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
}
