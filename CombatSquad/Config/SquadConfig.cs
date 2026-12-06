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
    public static ConfigEntry<float> RecruitCooldownSeconds;
    public static ConfigEntry<bool> EnableGpsMarkers;
    public static ConfigEntry<bool> IncludeVanillaKelvinInCombat;
    public static ConfigEntry<float> CombatDamageMultiplier;
    public static ConfigEntry<float> AutoReviveSeconds;
    public static ConfigEntry<string> CommandKeyName;
    public static ConfigEntry<bool> UseSoldierBody;

    public static void Init()
    {
        Category = ConfigSystem.CreateFileCategory("CombatSquad", "Combat Squad", "CombatSquad.cfg");

        MaxCompanions = Category.CreateEntry(
            "max_companions",
            6,
            "Max Squad Size",
            "Maximum recruited soldiers (1-9, excluding vanilla Kelvin).",
            false,
            false,
            null);
        MaxCompanions.SetRange(1f, 9f);

        RecruitCooldownSeconds = Category.CreateEntry(
            "recruit_cooldown",
            30f,
            "Flare Cooldown (s)",
            "Cooldown in seconds between flare recruitment calls.",
            false,
            false,
            null);
        RecruitCooldownSeconds.SetRange(5f, 300f);

        EnableGpsMarkers = Category.CreateEntry(
            "enable_gps",
            true,
            "GPS Markers",
            "Show GPS markers on recruited squad soldiers.",
            false,
            false,
            null);

        IncludeVanillaKelvinInCombat = Category.CreateEntry(
            "kelvin_combat",
            false,
            "Vanilla Kelvin Combat",
            "Allow vanilla Kelvin to fight nearby enemies automatically.",
            false,
            false,
            null);

        CombatDamageMultiplier = Category.CreateEntry(
            "combat_damage_mult",
            1.0f,
            "Combat Damage Mult",
            "Melee damage multiplier for squad soldiers.",
            false,
            false,
            null);
        CombatDamageMultiplier.SetRange(0.25f, 3.0f);

        AutoReviveSeconds = Category.CreateEntry(
            "auto_revive_seconds",
            15f,
            "Auto Revive (s)",
            "Seconds before a downed soldier recovers if not revived sooner by a Medic or player.",
            false,
            false,
            null);
        AutoReviveSeconds.SetRange(3f, 120f);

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

    public static float GetRecruitCooldown() => System.Math.Clamp(RecruitCooldownSeconds?.Value ?? 30f, 5f, 300f);

    public static float GetDamageMultiplier() => System.Math.Clamp(CombatDamageMultiplier?.Value ?? 1.0f, 0.25f, 3.0f);

    public static float GetAutoReviveSeconds() => System.Math.Clamp(AutoReviveSeconds?.Value ?? 15f, 3f, 120f);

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
