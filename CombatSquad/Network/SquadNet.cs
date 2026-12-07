using Bolt;
using CombatSquad.Config;
using CombatSquad.Core;
using CombatSquad.Data;
using CombatSquad.UI;
using RedLoader;
using RedLoader.Utils;
using Sons.Items.Core;
using SonsSdk;
using SonsSdk.Networking;
using TheForest.Utils;
using UdpKit;
using UnityEngine;

namespace CombatSquad.Network;

public class SquadNet : Packets.NetEvent
{
    public enum Kind : byte
    {
        Hello = 1,
        SquadSync = 2,
        Feedback = 3,
        OpenRecruitChoice = 4,
        SubmitRecruitChoice = 5,
        SetRole = 6,
        SetOrder = 7,
        SetWeapon = 8,
        SetSquadBase = 9,
        SetAllSoldiersOrder = 10,
        DismissMember = 11,
        ShotFx = 12,
        HandItemSync = 13,
        SetBuilderRadius = 14,
        SetBuilderAutoBuild = 15
    }

    public static readonly SquadNet Event = new();
    public override string Id => "CombatSquad_Net";

    public static ulong Me =>
        !LoaderEnvironment.IsDedicatedServer &&
        LocalPlayer.Transform != null &&
        LocalPlayer.Transform.GetComponent<BoltEntity>() is { } e &&
        e.isAttached
            ? e.networkId.PackedValue
            : 0;

    public void SendHello()
    {
        if (!BoltNetwork.isClient) return;
        var p = NewPacket(1, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.Hello);
        Send(p);
    }

    public void RequestRecruitChoice(int uniqueId, SquadRole role, SquadOrder order, bool deployToBase, Vector3 fallbackPos)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.ApplyRecruitChoice(uniqueId, role, order, deployToBase, fallbackPos, Me);
            return;
        }

        var p = NewPacket(20, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SubmitRecruitChoice);
        p.Packet.WriteInt(uniqueId);
        p.Packet.WriteByte((byte)role);
        p.Packet.WriteByte((byte)order);
        p.Packet.WriteBool(deployToBase);
        WriteVec3(p.Packet, fallbackPos);
        Send(p);
    }

    public void RequestSetRole(int uniqueId, SquadRole role, Vector3 anchorPos)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetMemberRole(uniqueId, role, anchorPos, Me);
            return;
        }

        var p = NewPacket(18, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetRole);
        p.Packet.WriteInt(uniqueId);
        p.Packet.WriteByte((byte)role);
        WriteVec3(p.Packet, anchorPos);
        Send(p);
    }

    public void RequestSetOrder(int uniqueId, SquadOrder order, Vector3 anchorPos)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetMemberOrder(uniqueId, order, anchorPos, Me);
            return;
        }

        var p = NewPacket(18, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetOrder);
        p.Packet.WriteInt(uniqueId);
        p.Packet.WriteByte((byte)order);
        WriteVec3(p.Packet, anchorPos);
        Send(p);
    }

    public void RequestSetWeapon(int uniqueId, WeaponStyle weapon)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetMemberWeapon(uniqueId, weapon, Me);
            return;
        }

        var p = NewPacket(6, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetWeapon);
        p.Packet.WriteInt(uniqueId);
        p.Packet.WriteByte((byte)weapon);
        Send(p);
    }

    public void RequestSetSquadBase(Vector3 pos)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetSquadBasePosition(pos, Me);
            return;
        }

        var p = NewPacket(13, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetSquadBase);
        WriteVec3(p.Packet, pos);
        Send(p);
    }

    public void RequestSetAllSoldiersOrder(SquadOrder order, Vector3 leaderPos)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetAllSoldiersOrder(order, leaderPos, Me);
            return;
        }

        var p = NewPacket(14, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetAllSoldiersOrder);
        p.Packet.WriteByte((byte)order);
        WriteVec3(p.Packet, leaderPos);
        Send(p);
    }

    public void RequestSetBuilderRadius(float meters)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetBuilderRadius(meters, Me);
            return;
        }

        var p = NewPacket(5, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetBuilderRadius);
        p.Packet.WriteFloat(meters);
        Send(p);
    }

    public void RequestSetBuilderAutoBuild(bool enabled)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.SetBuilderAutoBuild(enabled, Me);
            return;
        }

        var p = NewPacket(2, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SetBuilderAutoBuild);
        p.Packet.WriteBool(enabled);
        Send(p);
    }

    public void RequestDismiss(int uniqueId)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.DismissByUniqueId(uniqueId, Me);
            return;
        }

        var p = NewPacket(5, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.DismissMember);
        p.Packet.WriteInt(uniqueId);
        Send(p);
    }

    public void SendOpenRecruitChoice(ulong targetPlayerId, int uniqueId, string callsign)
    {
        if (!BoltNetwork.isRunning || (!BoltNetwork.isClient && (targetPlayerId == 0 || targetPlayerId == Me)))
        {
            SquadCommandUi.OpenRecruitChoicePopup(uniqueId, callsign);
            return;
        }

        if (!BoltNetwork.isServer) return;
        var conn = ConnectionOf(targetPlayerId);
        if (conn == null) return;

        var p = NewPacket(48, conn);
        p.Packet.WriteByte((byte)Kind.OpenRecruitChoice);
        p.Packet.WriteInt(uniqueId);
        p.Packet.WriteString(callsign ?? string.Empty);
        Send(p);
    }

    public void BroadcastShotFx(Vector3 muzzlePos, Vector3 targetPos, WeaponStyle style)
    {
        if (!BoltNetwork.isServer) return;

        var p = NewPacket(26, GlobalTargets.Others);
        p.Packet.WriteByte((byte)Kind.ShotFx);
        WriteVec3(p.Packet, muzzlePos);
        WriteVec3(p.Packet, targetPos);
        p.Packet.WriteByte((byte)style);
        Send(p);
    }

    public void BroadcastHandItem(int uniqueId, int itemId)
    {
        if (!BoltNetwork.isServer) return;

        var p = NewPacket(9, GlobalTargets.Others);
        p.Packet.WriteByte((byte)Kind.HandItemSync);
        p.Packet.WriteInt(uniqueId);
        p.Packet.WriteInt(itemId);
        Send(p);
    }

    public void BroadcastSync(List<CompanionRecord> records)
    {
        if (!BoltNetwork.isServer) return;

        int count = records.Count;
        int size = 23 + count * 84;
        var p = NewPacket(size, GlobalTargets.Others);
        p.Packet.WriteByte((byte)Kind.SquadSync);
        p.Packet.WriteBool(BaseAnchorTracker.HasBase);
        WriteVec3(p.Packet, BaseAnchorTracker.BasePosition);
        p.Packet.WriteFloat(SquadConfig.GetBuilderBaseRadius());
        p.Packet.WriteBool(SquadConfig.IsBuilderAutoBuildEnabled());
        p.Packet.WriteInt(count);
        for (int i = 0; i < count; i++)
        {
            var r = records[i];
            p.Packet.WriteInt(r.UniqueId);
            p.Packet.WriteString(r.Callsign ?? string.Empty);
            p.Packet.WriteInt(r.OutfitIndex);
            p.Packet.WriteInt(r.RaceIndex);
            p.Packet.WriteByte((byte)r.Role);
            p.Packet.WriteByte((byte)r.Order);
            p.Packet.WriteByte((byte)r.Weapon);
            p.Packet.WriteBool(r.HasAnchor);
            p.Packet.WriteBool(r.IsPendingRescue);
            p.Packet.WriteBool(r.IsPlayerModel);
        }
        Send(p);
    }

    public void SendFeedback(ulong targetPlayerId, string message)
    {
        if (string.IsNullOrEmpty(message)) return;

        if (!BoltNetwork.isRunning || (!BoltNetwork.isClient && (targetPlayerId == 0 || targetPlayerId == Me)))
        {
            ShowLocalHudMessage(message);
            return;
        }

        if (!BoltNetwork.isServer) return;

        var conn = ConnectionOf(targetPlayerId);
        if (conn == null) return;

        int payloadSize = 4 + System.Math.Max(message.Length * 3, 64);
        var p = NewPacket(payloadSize, conn);
        p.Packet.WriteByte((byte)Kind.Feedback);
        p.Packet.WriteString(message);
        Send(p);
    }

    public static void BroadcastGlobalMessage(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        ShowLocalHudMessage(message);

        if (BoltNetwork.isServer)
        {
            int payloadSize = 4 + System.Math.Max(message.Length * 3, 64);
            var p = Event.NewPacket(payloadSize, GlobalTargets.Others);
            p.Packet.WriteByte((byte)Kind.Feedback);
            p.Packet.WriteString(message);
            Event.Send(p);
        }
    }

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        var kind = (Kind)packet.ReadByte();
        switch (kind)
        {
            case Kind.Hello when BoltNetwork.isServer:
                SquadManager.BroadcastCurrentSquad();
                break;

            case Kind.SubmitRecruitChoice when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                var role = (SquadRole)packet.ReadByte();
                var order = (SquadOrder)packet.ReadByte();
                bool deploy = packet.ReadBool();
                var fallback = ReadVec3(packet);
                if (!IsFinite(fallback)) return;
                SquadManager.ApplyRecruitChoice(uid, role, order, deploy, fallback, PlayerOf(from));
                break;
            }

            case Kind.SetRole when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                var role = (SquadRole)packet.ReadByte();
                var anchor = ReadVec3(packet);
                if (!IsFinite(anchor)) return;
                SquadManager.SetMemberRole(uid, role, anchor, PlayerOf(from));
                break;
            }

            case Kind.SetOrder when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                var order = (SquadOrder)packet.ReadByte();
                var anchor = ReadVec3(packet);
                if (!IsFinite(anchor)) return;
                SquadManager.SetMemberOrder(uid, order, anchor, PlayerOf(from));
                break;
            }

            case Kind.SetWeapon when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                var weapon = (WeaponStyle)packet.ReadByte();
                SquadManager.SetMemberWeapon(uid, weapon, PlayerOf(from));
                break;
            }

            case Kind.SetSquadBase when BoltNetwork.isServer:
            {
                var pos = ReadVec3(packet);
                if (!IsFinite(pos)) return;
                SquadManager.SetSquadBasePosition(pos, PlayerOf(from));
                break;
            }

            case Kind.SetAllSoldiersOrder when BoltNetwork.isServer:
            {
                var order = (SquadOrder)packet.ReadByte();
                var pos = ReadVec3(packet);
                if (!IsFinite(pos)) return;
                SquadManager.SetAllSoldiersOrder(order, pos, PlayerOf(from));
                break;
            }

            case Kind.DismissMember when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                SquadManager.DismissByUniqueId(uid, PlayerOf(from));
                break;
            }

            case Kind.SetBuilderRadius when BoltNetwork.isServer:
            {
                float radius = packet.ReadFloat();
                if (float.IsNaN(radius) || float.IsInfinity(radius)) return;
                SquadManager.SetBuilderRadius(radius, PlayerOf(from));
                break;
            }

            case Kind.SetBuilderAutoBuild when BoltNetwork.isServer:
            {
                bool enabled = packet.ReadBool();
                SquadManager.SetBuilderAutoBuild(enabled, PlayerOf(from));
                break;
            }

            case Kind.OpenRecruitChoice when BoltNetwork.isClient:
            {
                int uid = packet.ReadInt();
                string callsign = packet.ReadString();
                SquadCommandUi.OpenRecruitChoicePopup(uid, callsign);
                break;
            }

            case Kind.SquadSync when BoltNetwork.isClient:
            {
                bool hasBase = packet.ReadBool();
                var basePos = ReadVec3(packet);
                if (IsFinite(basePos))
                {
                    BaseAnchorTracker.ApplyClientSync(hasBase, basePos);
                }

                float radius = packet.ReadFloat();
                if (!float.IsNaN(radius) && !float.IsInfinity(radius))
                {
                    SquadConfig.SetBuilderBaseRadius(radius);
                }

                bool autoBuild = packet.ReadBool();
                SquadConfig.SetBuilderAutoBuild(autoBuild);

                int count = packet.ReadInt();
                var records = new List<CompanionRecord>(System.Math.Max(0, count));
                for (int i = 0; i < count; i++)
                {
                    records.Add(new CompanionRecord
                    {
                        UniqueId = packet.ReadInt(),
                        Callsign = packet.ReadString(),
                        OutfitIndex = packet.ReadInt(),
                        RaceIndex = packet.ReadInt(),
                        Role = (SquadRole)packet.ReadByte(),
                        Order = (SquadOrder)packet.ReadByte(),
                        Weapon = (WeaponStyle)packet.ReadByte(),
                        HasAnchor = packet.ReadBool(),
                        IsPendingRescue = packet.ReadBool(),
                        IsPlayerModel = packet.ReadBool()
                    });
                }
                SquadManager.ApplyClientSnapshot(records);
                break;
            }

            case Kind.Feedback when BoltNetwork.isClient:
            {
                string msg = packet.ReadString();
                ShowLocalHudMessage(msg);
                break;
            }

            case Kind.ShotFx when BoltNetwork.isClient:
            {
                var muzzle = ReadVec3(packet);
                var target = ReadVec3(packet);
                var style = (WeaponStyle)packet.ReadByte();
                if (IsFinite(muzzle) && IsFinite(target))
                {
                    ProjectileFx.FireVisualShot(muzzle, target, style, playAudio: true);
                }
                break;
            }

            case Kind.HandItemSync when BoltNetwork.isClient:
            {
                int uid = packet.ReadInt();
                int itemId = packet.ReadInt();
                var actor = SquadManager.FindLiveActorByUniqueId(uid);
                if (actor != null)
                {
                    SoldierAppearance.AttachItemProp(actor, CompanionMember.FindRobbyComponent(actor), itemId);
                }
                break;
            }
        }
    }

    public static void ShowLocalHudMessage(string message)
    {
        if (LoaderEnvironment.IsDedicatedServer || string.IsNullOrEmpty(message)) return;
        RLog.Msg("[CombatSquad] " + message);
        try
        {
            if (HudGui._instance != null)
            {
                var iconData = ItemDatabaseManager.ItemById(ItemTools.Identifiers.RepairTool)?._uiData;
                HudGui._instance.DisplayGeneralMessage(message, 4.5f, iconData);
            }
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] HUD message error: " + e.Message);
        }
    }

    private static void WriteVec3(UdpPacket p, Vector3 v)
    {
        p.WriteFloat(v.x);
        p.WriteFloat(v.y);
        p.WriteFloat(v.z);
    }

    private static Vector3 ReadVec3(UdpPacket p) =>
        new(p.ReadFloat(), p.ReadFloat(), p.ReadFloat());

    private static bool IsFinite(Vector3 v) =>
        !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
        !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
        !float.IsNaN(v.z) && !float.IsInfinity(v.z);

    private static ulong PlayerOf(BoltConnection c)
    {
        if (c == null || PlayerTracker.Instance == null) return 0;
        var players = PlayerTracker.Instance.AllPlayers;
        if (players == null) return 0;

        for (int i = 0; i < players.Count; i++)
        {
            var go = players[i];
            if (go == null) continue;
            var e = go.GetComponent<BoltEntity>();
            if (e != null && e.isAttached &&
                (e.source?.ConnectionId == c.ConnectionId || e.controller?.ConnectionId == c.ConnectionId))
            {
                return e.networkId.PackedValue;
            }
        }
        return 0;
    }

    private static BoltConnection ConnectionOf(ulong playerId)
    {
        if (playerId == 0 || PlayerTracker.Instance == null) return null;
        var players = PlayerTracker.Instance.AllPlayers;
        if (players == null) return null;

        for (int i = 0; i < players.Count; i++)
        {
            var go = players[i];
            if (go == null) continue;
            var e = go.GetComponent<BoltEntity>();
            if (e != null && e.isAttached && e.networkId.PackedValue == playerId)
            {
                return e.source ?? e.controller;
            }
        }
        return null;
    }
}
