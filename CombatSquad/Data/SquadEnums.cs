using SonsSdk;
using UnityEngine;

namespace CombatSquad.Data;

public enum SquadRole : byte
{
    Soldier = 0,
    Builder = 1
}

public enum SquadOrder : byte
{
    Accompany = 0,
    StayAtBase = 1
}

public enum WeaponStyle : byte
{
    RoleDefault = 0,
    Rifle = 1,
    Shotgun = 2,
    Pistol = 3,
    Crossbow = 4,
    TacticalBow = 5
}

public readonly struct RangedWeaponSpec
{
    public readonly WeaponStyle Style;
    public readonly int ItemId;
    public readonly float MinRange;
    public readonly float PreferredRange;
    public readonly float MaxRange;
    public readonly float BaseDamage;
    public readonly float FireCooldown;
    public readonly float ProjectileSpeed;
    public readonly int PelletCount;
    public readonly float SpreadDegrees;
    public readonly Color TracerColor;
    public readonly float TracerWidth;
    public readonly float TracerStreakMeters;
    public readonly bool IsFirearm;
    public readonly string FallbackFmodEvent;

    public RangedWeaponSpec(
        WeaponStyle style,
        int itemId,
        float minRange,
        float preferredRange,
        float maxRange,
        float baseDamage,
        float fireCooldown,
        float projectileSpeed,
        int pelletCount,
        float spreadDegrees,
        Color tracerColor,
        float tracerWidth,
        float tracerStreakMeters,
        bool isFirearm,
        string fallbackFmodEvent)
    {
        Style = style;
        ItemId = itemId;
        MinRange = minRange;
        PreferredRange = preferredRange;
        MaxRange = maxRange;
        BaseDamage = baseDamage;
        FireCooldown = fireCooldown;
        ProjectileSpeed = projectileSpeed;
        PelletCount = pelletCount;
        SpreadDegrees = spreadDegrees;
        TracerColor = tracerColor;
        TracerWidth = tracerWidth;
        TracerStreakMeters = tracerStreakMeters;
        IsFirearm = isFirearm;
        FallbackFmodEvent = fallbackFmodEvent;
    }
}

public static class SquadRoleInfo
{
    private static readonly RangedWeaponSpec RifleSpec = new(
        WeaponStyle.Rifle,
        ItemTools.Identifiers.Rifle,
        minRange: 6.0f,
        preferredRange: 18.0f,
        maxRange: 34.0f,
        baseDamage: 38f,
        fireCooldown: 1.35f,
        projectileSpeed: 95f,
        pelletCount: 1,
        spreadDegrees: 0.6f,
        tracerColor: new Color(1.0f, 0.84f, 0.35f, 1f),
        tracerWidth: 0.032f,
        tracerStreakMeters: 3.4f,
        isFirearm: true,
        fallbackFmodEvent: "event:/SotF Events/weapons/rifle/rifle_fire");

    private static readonly RangedWeaponSpec ShotgunSpec = new(
        WeaponStyle.Shotgun,
        ItemTools.Identifiers.ShotgunPumpAction,
        minRange: 3.5f,
        preferredRange: 10.0f,
        maxRange: 17.0f,
        baseDamage: 48f,
        fireCooldown: 1.55f,
        projectileSpeed: 80f,
        pelletCount: 5,
        spreadDegrees: 4.5f,
        tracerColor: new Color(1.0f, 0.56f, 0.18f, 1f),
        tracerWidth: 0.026f,
        tracerStreakMeters: 2.2f,
        isFirearm: true,
        fallbackFmodEvent: "event:/SotF Events/weapons/shotgun/shotgun_fire");

    private static readonly RangedWeaponSpec PistolSpec = new(
        WeaponStyle.Pistol,
        ItemTools.Identifiers.CompactPistol,
        minRange: 4.5f,
        preferredRange: 13.0f,
        maxRange: 24.0f,
        baseDamage: 24f,
        fireCooldown: 0.78f,
        projectileSpeed: 85f,
        pelletCount: 1,
        spreadDegrees: 1.2f,
        tracerColor: new Color(1.0f, 0.94f, 0.58f, 1f),
        tracerWidth: 0.025f,
        tracerStreakMeters: 2.4f,
        isFirearm: true,
        fallbackFmodEvent: "event:/SotF Events/weapons/pistol/pistol_fire");

    private static readonly RangedWeaponSpec CrossbowSpec = new(
        WeaponStyle.Crossbow,
        ItemTools.Identifiers.Crossbow,
        minRange: 5.0f,
        preferredRange: 16.0f,
        maxRange: 30.0f,
        baseDamage: 42f,
        fireCooldown: 1.65f,
        projectileSpeed: 52f,
        pelletCount: 1,
        spreadDegrees: 0.4f,
        tracerColor: new Color(0.80f, 0.96f, 1.0f, 1f),
        tracerWidth: 0.028f,
        tracerStreakMeters: 0.95f,
        isFirearm: false,
        fallbackFmodEvent: "event:/SotF Events/weapons/crossbow/crossbow_fire");

    private static readonly RangedWeaponSpec TacticalBowSpec = new(
        WeaponStyle.TacticalBow,
        ItemTools.Identifiers.TacticalBow,
        minRange: 5.0f,
        preferredRange: 14.0f,
        maxRange: 26.0f,
        baseDamage: 28f,
        fireCooldown: 1.15f,
        projectileSpeed: 44f,
        pelletCount: 1,
        spreadDegrees: 0.9f,
        tracerColor: new Color(0.84f, 0.88f, 0.92f, 1f),
        tracerWidth: 0.022f,
        tracerStreakMeters: 0.90f,
        isFirearm: false,
        fallbackFmodEvent: "event:/SotF Events/weapons/bow/bow_release");

    public static WeaponStyle ResolveWeaponStyle(WeaponStyle style, SquadRole _) =>
        style == WeaponStyle.RoleDefault ? WeaponStyle.Rifle : style;

    public static RangedWeaponSpec GetWeaponSpec(WeaponStyle style, SquadRole role) =>
        ResolveWeaponStyle(style, role) switch
        {
            WeaponStyle.Rifle => RifleSpec,
            WeaponStyle.Shotgun => ShotgunSpec,
            WeaponStyle.Pistol => PistolSpec,
            WeaponStyle.Crossbow => CrossbowSpec,
            WeaponStyle.TacticalBow => TacticalBowSpec,
            _ => RifleSpec
        };

    public static string DisplayName(SquadRole role) => role == SquadRole.Builder ? "Builder" : "Soldier";

    public static string ShortTag(SquadRole role) => role == SquadRole.Builder ? "BLD" : "SOL";

    public static string OrderDisplayName(SquadOrder order) => order == SquadOrder.StayAtBase ? "Stay at Base" : "Accompany Me";

    public static string WeaponDisplayName(WeaponStyle style) => style switch
    {
        WeaponStyle.RoleDefault => "Default (Rifle)",
        WeaponStyle.Rifle => "Rifle",
        WeaponStyle.Shotgun => "Shotgun",
        WeaponStyle.Pistol => "Compact Pistol",
        WeaponStyle.Crossbow => "Crossbow",
        WeaponStyle.TacticalBow => "Tactical Bow",
        _ => "Rifle"
    };

    public static string RoleDescription(SquadRole role) => role switch
    {
        SquadRole.Builder => "Peaceful & invulnerable: stays in your base, rapidly builds blueprints & repairs structures, then stands calmly at post.",
        SquadRole.Soldier => "Combat specialist: accompanies you anywhere (opening doors/gates) or guards your base perimeter with ranged weapons.",
        _ => string.Empty
    };
}
