using CombatSquad.Config;
using CombatSquad.Core;
using CombatSquad.Data;
using CombatSquad.Network;
using CombatSquad.UI;
using RedLoader;
using SonsSdk;
using SonsSdk.Attributes;
using SonsSdk.Networking;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad;

public class CombatSquadMod : SonsMod, ICustomSaveable<SquadSaveData>, IOnBeforeLoadSaveReceiver
{
    private const float FastTickInterval = 0.05f;
    private const float SlowTickInterval = 0.50f;

    private static readonly HashSet<string> LoggedErrors = new();
    private static float _nextFastTickTime;
    private static float _nextSlowTickTime;

    private bool _setup;

    public CombatSquadMod()
    {
        HarmonyPatchAll = true;
    }

    public string Name => "CombatSquad";
    public bool IncludeInPlayerSave => false;

    public SquadSaveData Save() => SquadManager.ExportSaveData();

    public void Load(SquadSaveData data)
    {
        if (BoltNetwork.isClient) return;
        SquadManager.LoadSaveData(data);
    }

    protected override void OnInitializeMod()
    {
        SquadConfig.Init();
    }

    protected override void OnSdkInitialized()
    {
        Setup();
        SquadConfig.RegisterSettings(this);
    }

    public void OnBeforeLoadSave() => Setup();

    protected override void OnGameStart()
    {
        Setup();
        WorldCache.ScheduleInitialScan();
        if (BoltNetwork.isClient)
        {
            SquadNet.Event.SendHello();
        }
    }

    private void Setup()
    {
        if (_setup) return;
        _setup = true;

        SonsSaveTools.Register(this);
        Packets.Register(SquadNet.Event);
        GlobalEvents.OnUpdate.Subscribe(OnTick);
        GlobalEvents.OnLateUpdate.Subscribe(OnLateTick);
        SdkEvents.OnSonsSceneInitialized.Subscribe(scene =>
        {
            if (scene == ESonsScene.Title)
            {
                SquadCommandUi.Reset();
                SquadManager.Reset();
                WorldCache.Reset();
                ProjectileFx.Reset();
                DoorController.Reset();
            }
        });
    }

    private static void OnTick()
    {
        try
        {
            SquadCommandUi.Tick();
            ProjectileFx.Tick(Time.deltaTime);

            float now = Time.time;
            if (now >= _nextFastTickTime)
            {
                float dt = _nextFastTickTime <= 0f ? FastTickInterval : System.Math.Min(0.2f, now - (_nextFastTickTime - FastTickInterval));
                _nextFastTickTime = now + FastTickInterval;
                SquadManager.FastTick(dt);
            }

            if (now >= _nextSlowTickTime)
            {
                _nextSlowTickTime = now + SlowTickInterval;
                SquadManager.SlowTick();
            }
        }
        catch (Exception e)
        {
            if (LoggedErrors.Add(e.Message))
            {
                RLog.Error("[CombatSquad] " + e);
            }
        }
    }

    private static void OnLateTick()
    {
        try
        {
            SquadCommandUi.LateUpdate();
        }
        catch (Exception e)
        {
            if (LoggedErrors.Add(e.Message))
            {
                RLog.Error("[CombatSquad] " + e);
            }
        }
    }

    [DebugCommand("squad")]
    private static void Command(string args)
    {
        var raw = (args ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw) || raw.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            RLog.Msg("[CombatSquad] " + SquadManager.GetStatusSummary());
            return;
        }

        var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sub = parts[0].ToLowerInvariant();

        if (sub == "inspect")
        {
            SquadManager.InspectRobby();
            return;
        }

        if (sub == "help")
        {
            PrintUsage();
            return;
        }

        if (BoltNetwork.isClient)
        {
            RLog.Msg("[CombatSquad] Use the Tactipad command key (" + SquadConfig.GetCommandKeyCode() + ") on clients.");
            return;
        }

        var origin = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;

        switch (sub)
        {
            case "recruit":
            {
                bool instant = parts.Length >= 2 && parts[1].Equals("instant", StringComparison.OrdinalIgnoreCase);
                SquadRole role = SquadRole.Soldier;
                if (parts.Length >= 3 && Enum.TryParse<SquadRole>(parts[2], true, out var parsedRole))
                {
                    role = parsedRole;
                }
                else if (!instant && parts.Length >= 2 && Enum.TryParse<SquadRole>(parts[1], true, out var directRole))
                {
                    role = directRole;
                }
                SquadManager.HandleRecruitRequest(origin, SquadNet.Me, instant: instant, bypassCooldown: true, initialRole: role);
                break;
            }

            case "role" when parts.Length >= 3:
            {
                if (!Enum.TryParse<SquadRole>(parts[2], true, out var role))
                {
                    RLog.Msg("[CombatSquad] Roles: soldier, guard, hunter, builder, cook, gatherer, medic");
                    return;
                }

                if (parts[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var m in SquadManager.ActiveMembers.ToArray())
                    {
                        SquadManager.SetMemberRole(m.Record.UniqueId, role, origin, SquadNet.Me);
                    }
                }
                else if (SquadManager.FindByCallsign(parts[1]) is { } member)
                {
                    SquadManager.SetMemberRole(member.Record.UniqueId, role, origin, SquadNet.Me);
                }
                else
                {
                    RLog.Msg($"[CombatSquad] Soldier '{parts[1]}' not found.");
                }
                break;
            }

            case "order" when parts.Length >= 3:
            {
                if (!TryParseOrder(parts[2], out var order))
                {
                    RLog.Msg("[CombatSquad] Orders: auto, follow, guard, attack, passive");
                    return;
                }

                if (parts[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    SquadManager.ExecuteSquadOrder(order, origin, rallyNow: false, SquadNet.Me);
                }
                else if (SquadManager.FindByCallsign(parts[1]) is { } member)
                {
                    SquadManager.SetMemberOrder(member.Record.UniqueId, order, origin, SquadNet.Me);
                }
                else
                {
                    RLog.Msg($"[CombatSquad] Soldier '{parts[1]}' not found.");
                }
                break;
            }

            case "weapon" when parts.Length >= 3:
            {
                if (!TryParseWeapon(parts[2], out var weapon))
                {
                    RLog.Msg("[CombatSquad] Weapons: default, rifle, shotgun, pistol, crossbow, bow");
                    return;
                }

                if (parts[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var m in SquadManager.ActiveMembers.ToArray())
                    {
                        SquadManager.SetMemberWeapon(m.Record.UniqueId, weapon, SquadNet.Me);
                    }
                }
                else if (SquadManager.FindByCallsign(parts[1]) is { } member)
                {
                    SquadManager.SetMemberWeapon(member.Record.UniqueId, weapon, SquadNet.Me);
                }
                else
                {
                    RLog.Msg($"[CombatSquad] Soldier '{parts[1]}' not found.");
                }
                break;
            }

            case "rally":
                SquadManager.ExecuteSquadOrder(SquadOrder.Follow, origin, rallyNow: true, SquadNet.Me);
                break;

            case "dismiss":
            {
                if (parts.Length >= 2 && parts[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    int removed = SquadManager.Dismiss(origin, all: true);
                    RLog.Msg($"[CombatSquad] Dismissed {removed} soldier(s).");
                }
                else if (parts.Length >= 2 && SquadManager.FindByCallsign(parts[1]) is { } member)
                {
                    SquadManager.DismissByUniqueId(member.Record.UniqueId, SquadNet.Me);
                }
                else
                {
                    int removed = SquadManager.Dismiss(origin, all: false);
                    RLog.Msg($"[CombatSquad] Dismissed {removed} soldier.");
                }
                break;
            }

            default:
                PrintUsage();
                break;
        }
    }

    private static bool TryParseOrder(string raw, out SquadOrder order)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "auto": order = SquadOrder.Auto; return true;
            case "follow": order = SquadOrder.Follow; return true;
            case "guard":
            case "guardhere":
            case "hold": order = SquadOrder.GuardHere; return true;
            case "attack": order = SquadOrder.Attack; return true;
            case "passive": order = SquadOrder.Passive; return true;
            default: order = SquadOrder.Auto; return false;
        }
    }

    private static bool TryParseWeapon(string raw, out WeaponStyle weapon)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "default":
            case "roledefault": weapon = WeaponStyle.RoleDefault; return true;
            case "rifle": weapon = WeaponStyle.Rifle; return true;
            case "shotgun": weapon = WeaponStyle.Shotgun; return true;
            case "pistol":
            case "compactpistol": weapon = WeaponStyle.Pistol; return true;
            case "crossbow": weapon = WeaponStyle.Crossbow; return true;
            case "bow":
            case "tacticalbow": weapon = WeaponStyle.TacticalBow; return true;
            default: weapon = WeaponStyle.RoleDefault; return false;
        }
    }

    private static void PrintUsage()
    {
        RLog.Msg("[CombatSquad] Usage: squad status | recruit [instant] [role] | role <callsign|all> <role> | order <callsign|all> <order> | weapon <callsign|all> <weapon> | rally | dismiss [callsign|all] | inspect");
    }
}
