namespace CombatSquad.Data;

public class CompanionRecord
{
    public int UniqueId { get; set; }
    public string Callsign { get; set; } = string.Empty;
    public int OutfitIndex { get; set; }
    public bool IsPendingRescue { get; set; }

    public int RaceIndex { get; set; } = -1;
    public SquadRole Role { get; set; } = SquadRole.Soldier;
    public SquadOrder Order { get; set; } = SquadOrder.Auto;
    public WeaponStyle Weapon { get; set; } = WeaponStyle.RoleDefault;
    public bool HasAnchor { get; set; }
    public float AnchorX { get; set; }
    public float AnchorY { get; set; }
    public float AnchorZ { get; set; }
    public bool IsPlayerModel { get; set; }
}

public class SquadSaveData
{
    public int Version { get; set; } = 2;
    public List<CompanionRecord> Members { get; set; } = new();
}
