using RedLoader;
using RedLoader.Utils;
using SonsSdk;
using SUI;
using UnityEngine;

namespace CombatSquad.Config;

public static class SquadConfig
{
    public static ConfigCategory Category;
    public static ConfigEntry<int> MaxCompanions;
    public static ConfigEntry<bool> EnableGpsMarkers;
    public static ConfigEntry<bool> ShowUnrecruitedCampMarkers;
    public static ConfigEntry<float> CombatDamageMultiplier;
    public static ConfigEntry<float> AutoReviveSeconds;
    public static ConfigEntry<float> BuilderSwingInterval;
    public static ConfigEntry<float> BuilderBaseRadius;
    public static ConfigEntry<bool> BuilderAutoBuild;
    public static ConfigEntry<string> CommandKeyName;
    public static ConfigEntry<bool> UseSoldierBody;
    public static ConfigEntry<float> WalkAnimSpeed;
    public static ConfigEntry<float> JogAnimSpeed;

    public static void Init()
    {
        Category = ConfigSystem.CreateFileCategory("CombatSquad", "Combat Squad", "CombatSquad.cfg");

        MaxCompanions = Category.CreateEntry(
            "max_companions",
            6,
            "Max Squad Size",
            "Maximum recruited soldiers/builders (1-9, excluding vanilla Kelvin).",
            false,
            false,
            null);
        MaxCompanions.SetRange(1f, 9f);

        EnableGpsMarkers = Category.CreateEntry(
            "enable_gps",
            true,
            "Squad GPS Markers",
            "Show GPS markers on recruited squad members.",
            false,
            false,
            null);

        ShowUnrecruitedCampMarkers = Category.CreateEntry(
            "camp_gps_markers",
            true,
            "Camp Survivor GPS",
            "Show GPS marker when a stranded survivor spawns at a nearby abandoned camp.",
            false,
            false,
            null);

        CombatDamageMultiplier = Category.CreateEntry(
            "combat_damage_mult",
            1.0f,
            "Combat Damage Mult",
            "Ranged combat damage multiplier for squad soldiers.",
            false,
            false,
            null);
        CombatDamageMultiplier.SetRange(0.25f, 3.0f);

        AutoReviveSeconds = Category.CreateEntry(
            "auto_revive_seconds",
            15f,
            "Soldier Auto-Revive (s)",
            "Seconds before a downed Soldier recovers on their own.",
            false,
            false,
            null);
        AutoReviveSeconds.SetRange(3f, 120f);

        BuilderSwingInterval = Category.CreateEntry(
            "builder_swing_interval",
            0.75f,
            "Builder Build Speed (s)",
            "Seconds per blueprint ingredient added by a Builder (lower is faster).",
            false,
            false,
            null);
        BuilderSwingInterval.SetRange(0.25f, 2.5f);

        BuilderBaseRadius = Category.CreateEntry(
            "builder_base_radius",
            60f,
            "Builder Base Radius (m)",
            "Maximum distance from Base Anchor that Builders scan for blueprints and repairs.",
            false,
            false,
            null);
        BuilderBaseRadius.SetRange(15f, 150f);

        BuilderAutoBuild = Category.CreateEntry(
            "builder_auto_build",
            true,
            "Builder Auto-Build",
            "Allow Builders to automatically construct blueprints and repair structures at base.",
            false,
            false,
            null);

        CommandKeyName = Category.CreateEntry(
            "command_key",
            "K",
            "Command Key",
            "Key to open the Squad Command Panel (e.g. K, H, J, U, Y). Avoid G (Drop).",
            false,
            false,
            null);

        if (string.Equals(CommandKeyName.Value?.Trim(), "G", StringComparison.OrdinalIgnoreCase))
        {
            CommandKeyName.Value = "K";
            Category.SaveToFile(false);
        }

        UseSoldierBody = Category.CreateEntry(
            "use_soldier_body",
            true,
            "Use Soldier Model",
            "Spawn recruited companions using tactical soldier bodies instead of Kelvin's face.",
            false,
            false,
            null);

        WalkAnimSpeed = Category.CreateEntry(
            "walk_anim_speed",
            0.22f,
            "Walk Anim Speed",
            "Animator Speed value for calm walking.",
            false,
            false,
            null);
        WalkAnimSpeed.SetRange(0.08f, 0.45f);

        JogAnimSpeed = Category.CreateEntry(
            "jog_anim_speed",
            0.62f,
            "Jog Anim Speed",
            "Animator Speed value for sprinting/jogging to catch up or engage threats.",
            false,
            false,
            null);
        JogAnimSpeed.SetRange(0.35f, 1.00f);
    }

    public static void RegisterSettings(SonsMod mod)
    {
        if (LoaderEnvironment.IsDedicatedServer) return;
        try
        {
            SettingsRegistry.CreateSettings(mod, null, typeof(SquadConfig), false, null);
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] Settings UI registration failed: " + e.Message);
        }
    }

    public static int GetMaxCompanions() => System.Math.Clamp(MaxCompanions?.Value ?? 6, 1, 9);

    public static float GetDamageMultiplier() => System.Math.Clamp(CombatDamageMultiplier?.Value ?? 1.0f, 0.25f, 3.0f);

    public static float GetAutoReviveSeconds() => System.Math.Clamp(AutoReviveSeconds?.Value ?? 15f, 3f, 120f);

    public static float GetBuilderSwingInterval() => System.Math.Clamp(BuilderSwingInterval?.Value ?? 0.75f, 0.25f, 2.5f);

    public static float GetBuilderBaseRadius() => System.Math.Clamp(BuilderBaseRadius?.Value ?? 60f, 15f, 150f);

    public static void SetBuilderBaseRadius(float meters)
    {
        if (BuilderBaseRadius == null) return;
        BuilderBaseRadius.Value = System.Math.Clamp(meters, 15f, 150f);
        Category?.SaveToFile(false);
    }

    public static bool IsBuilderAutoBuildEnabled() => BuilderAutoBuild?.Value ?? true;

    public static void SetBuilderAutoBuild(bool enabled)
    {
        if (BuilderAutoBuild == null) return;
        BuilderAutoBuild.Value = enabled;
        Category?.SaveToFile(false);
    }

    public static float GetWalkAnimSpeed() => System.Math.Clamp(WalkAnimSpeed?.Value ?? 0.22f, 0.08f, 0.45f);

    public static float GetJogAnimSpeed() => System.Math.Clamp(JogAnimSpeed?.Value ?? 0.62f, 0.35f, 1.00f);

    public static KeyCode GetCommandKeyCode()
    {
        var raw = CommandKeyName?.Value?.Trim();
        if (!string.IsNullOrEmpty(raw) && Enum.TryParse<KeyCode>(raw, true, out var kc))
        {
            return kc;
        }
        return KeyCode.K;
    }
}
