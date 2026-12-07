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
    private const float AiTickInterval = 0.20f;
    private const float SlowTickInterval = 0.50f;

    private static readonly HashSet<string> LoggedErrors = new();
    private static float _nextAiTickTime;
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
        CampRecruitmentManager.ScheduleCampScan();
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
                BaseAnchorTracker.Reset();
                CampRecruitmentManager.Reset();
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
            SquadManager.LocomotionTick(Time.deltaTime);

            float now = Time.time;
            if (now >= _nextAiTickTime)
            {
                float dt = _nextAiTickTime <= 0f ? AiTickInterval : System.Math.Min(0.35f, now - (_nextAiTickTime - AiTickInterval));
                _nextAiTickTime = now + AiTickInterval;
                SquadManager.AiDecisionTick(dt);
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

        if (sub == "camps")
        {
            RLog.Msg("[CombatSquad] " + CampRecruitmentManager.GetCampSummary());
            return;
        }

        if (sub == "debug")
        {
            SquadManager.StartDebugTelemetry(parts.Length >= 2 ? parts[1] : "all");
            return;
        }

        if (sub == "blueprints")
        {
            var refPos = BaseAnchorTracker.GetBaseOrFallback(LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero);
            RLog.Msg("[CombatSquad] " + WorldCache.GetBlueprintsDebugSummary(refPos));
            return;
        }

        if (sub == "help")
        {
            PrintUsage();
            return;
        }

        if (BoltNetwork.isClient)
        {
            RLog.Msg("[CombatSquad] Use the Command Panel key (" + SquadConfig.GetCommandKeyCode() + ") on clients.");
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
                SquadManager.HandleRecruitRequest(origin, SquadNet.Me, instant: instant, initialRole: role);
                break;
            }

            case "role" when parts.Length >= 3:
            {
                if (!Enum.TryParse<SquadRole>(parts[2], true, out var role))
                {
                    RLog.Msg("[CombatSquad] Roles: soldier, builder");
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
                    RLog.Msg($"[CombatSquad] Member '{parts[1]}' not found.");
                }
                break;
            }

            case "mode" or "order" when parts.Length >= 3:
            {
                if (!TryParseOrder(parts[2], out var order))
                {
                    RLog.Msg("[CombatSquad] Modes: accompany, base");
                    return;
                }

                if (parts[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    SquadManager.SetAllSoldiersOrder(order, origin, SquadNet.Me);
                }
                else if (SquadManager.FindByCallsign(parts[1]) is { } member)
                {
                    SquadManager.SetMemberOrder(member.Record.UniqueId, order, origin, SquadNet.Me);
                }
                else
                {
                    RLog.Msg($"[CombatSquad] Member '{parts[1]}' not found.");
                }
                break;
            }

            case "weapon" when parts.Length >= 3:
            {
                if (!TryParseWeapon(parts[2], out var weapon))
                {
                    RLog.Msg("[CombatSquad] Weapons: rifle, shotgun, pistol, crossbow, bow");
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
                    RLog.Msg($"[CombatSquad] Member '{parts[1]}' not found.");
                }
                break;
            }

            case "setbase":
                SquadManager.SetSquadBasePosition(origin, SquadNet.Me);
                break;

            case "radius" when parts.Length >= 2 && float.TryParse(parts[1], out float radMeters):
                SquadManager.SetBuilderRadius(radMeters, SquadNet.Me);
                break;

            case "build" when parts.Length >= 2:
            {
                string mode = parts[1].Trim().ToLowerInvariant();
                bool enabled = mode switch
                {
                    "on" or "true" or "1" or "resume" => true,
                    "off" or "false" or "0" or "pause" => false,
                    _ => !SquadConfig.IsBuilderAutoBuildEnabled()
                };
                SquadManager.SetBuilderAutoBuild(enabled, SquadNet.Me);
                break;
            }

            case "dismiss":
            {
                if (parts.Length >= 2 && parts[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    int removed = SquadManager.Dismiss(origin, all: true);
                    RLog.Msg($"[CombatSquad] Dismissed {removed} member(s).");
                }
                else if (parts.Length >= 2 && SquadManager.FindByCallsign(parts[1]) is { } member)
                {
                    SquadManager.DismissByUniqueId(member.Record.UniqueId, SquadNet.Me);
                }
                else
                {
                    int removed = SquadManager.Dismiss(origin, all: false);
                    RLog.Msg($"[CombatSquad] Dismissed {removed} member.");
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
            case "accompany":
            case "follow": order = SquadOrder.Accompany; return true;
            case "base":
            case "stay":
            case "stayatbase":
            case "guard": order = SquadOrder.StayAtBase; return true;
            default: order = SquadOrder.Accompany; return false;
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
        RLog.Msg("[CombatSquad] Usage: squad status | camps | blueprints | recruit [instant] [soldier|builder] | role <callsign|all> <soldier|builder> | mode <callsign|all> <accompany|base> | weapon <callsign|all> <weapon> | radius <15-150> | build <on|off|toggle> | setbase | dismiss [callsign|all] | debug [callsign|all] | inspect");
    }
}
