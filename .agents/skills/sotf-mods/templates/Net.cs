using Bolt;
using SonsSdk.Networking;
using TheForest.Utils;
using UdpKit;
using UnityEngine;

namespace MyMod;

public class Net : Packets.NetEvent
{
    public enum Kind : byte { Hello, State, Request }

    public static readonly Net Event = new();
    public override string Id => "MyMod_Net";

    public static ulong Me => LocalPlayer.Transform && LocalPlayer.Transform.GetComponent<BoltEntity>() is { } e && e.isAttached ? e.networkId.PackedValue : 0;

    public void AskState()
    {
        if (!BoltNetwork.isClient) return;
        var p = NewPacket(1, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.Hello);
        Send(p);
    }

    public void Request(Vector3 at, int value)
    {
        if (!BoltNetwork.isClient)
        {
            Handle(at, value, 0);
            return;
        }
        var p = NewPacket(17, GlobalTargets.OnlyServer);
        p.Packet.WriteByte((byte)Kind.Request);
        p.Packet.WriteFloat(at.x);
        p.Packet.WriteFloat(at.y);
        p.Packet.WriteFloat(at.z);
        p.Packet.WriteInt(value);
        Send(p);
    }

    public void ShareState()
    {
        if (!BoltNetwork.isServer) return;
        var values = MyMod.State.Values;
        var p = NewPacket(5 + values.Count * 4, GlobalTargets.Others);
        p.Packet.WriteByte((byte)Kind.State);
        p.Packet.WriteInt(values.Count);
        foreach (var v in values) p.Packet.WriteFloat(v);
        Send(p);
    }

    static void Handle(Vector3 at, int value, ulong player)
    {
        MyMod.State.Values.Add(value);
        Event.ShareState();
    }

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        var kind = (Kind)packet.ReadByte();
        switch (kind)
        {
            case Kind.Hello when BoltNetwork.isServer:
                ShareState();
                break;
            case Kind.Request when BoltNetwork.isServer:
            {
                var at = new Vector3(packet.ReadFloat(), packet.ReadFloat(), packet.ReadFloat());
                var value = packet.ReadInt();
                Handle(at, value, PlayerOf(from));
                break;
            }
            case Kind.State when BoltNetwork.isClient:
            {
                var data = new MyMod.Data();
                var n = packet.ReadInt();
                for (var i = 0; i < n; i++) data.Values.Add(packet.ReadFloat());
                MyMod.Apply(data);
                break;
            }
        }
    }

    static ulong PlayerOf(BoltConnection c)
    {
        if (c == null) return 0;
        foreach (var p in PlayerTracker.Instance.AllPlayers)
            if (p && p.GetComponent<BoltEntity>() is { } e && e.isAttached && (e.source?.ConnectionId == c.ConnectionId || e.controller?.ConnectionId == c.ConnectionId))
                return e.networkId.PackedValue;
        return 0;
    }
}
