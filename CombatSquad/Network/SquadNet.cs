using Bolt;
using CombatSquad.Core;
using CombatSquad.Data;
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
        RequestRecruit = 2,
        SquadSync = 3,
        Feedback = 4,
        SetRole = 5,
        SetOrder = 6,
        SquadCommand = 7,
        SetWeapon = 8,
        DismissMember = 9,
        ShotFx = 10,
        HandItemSync = 11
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

    public void RequestRecruit(Vector3 origin)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.HandleRecruitRequest(origin, Me, instant: false, bypassCooldown: false);
            return;
        }

        var p = NewPacket(13, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.RequestRecruit);
        WriteVec3(p.Packet, origin);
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

    public void RequestSquadOrder(SquadOrder order, Vector3 leaderPos, bool rallyNow)
    {
        if (!BoltNetwork.isClient)
        {
            SquadManager.ExecuteSquadOrder(order, leaderPos, rallyNow, Me);
            return;
        }

        var p = NewPacket(15, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.SquadCommand);
        p.Packet.WriteByte((byte)order);
        p.Packet.WriteBool(rallyNow);
        WriteVec3(p.Packet, leaderPos);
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
        int size = 5 + count * 76;
        var p = NewPacket(size, GlobalTargets.Others);
        p.Packet.WriteByte((byte)Kind.SquadSync);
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

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        var kind = (Kind)packet.ReadByte();
        switch (kind)
        {
            case Kind.Hello when BoltNetwork.isServer:
                SquadManager.BroadcastCurrentSquad();
                break;

            case Kind.RequestRecruit when BoltNetwork.isServer:
            {
                var origin = ReadVec3(packet);
                if (!IsFinite(origin)) return;
                SquadManager.HandleRecruitRequest(origin, PlayerOf(from), instant: false, bypassCooldown: false);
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

            case Kind.SquadCommand when BoltNetwork.isServer:
            {
                var order = (SquadOrder)packet.ReadByte();
                bool rally = packet.ReadBool();
                var pos = ReadVec3(packet);
                if (!IsFinite(pos)) return;
                SquadManager.ExecuteSquadOrder(order, pos, rally, PlayerOf(from));
                break;
            }

            case Kind.SetWeapon when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                var weapon = (WeaponStyle)packet.ReadByte();
                SquadManager.SetMemberWeapon(uid, weapon, PlayerOf(from));
                break;
            }

            case Kind.DismissMember when BoltNetwork.isServer:
            {
                int uid = packet.ReadInt();
                SquadManager.DismissByUniqueId(uid, PlayerOf(from));
                break;
            }

            case Kind.SquadSync when BoltNetwork.isClient:
            {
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
                var flareData = ItemDatabaseManager.ItemById(ItemTools.Identifiers.Flare)?._uiData;
                HudGui._instance.DisplayGeneralMessage(message, 4f, flareData);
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
