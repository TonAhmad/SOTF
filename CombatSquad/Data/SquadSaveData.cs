namespace CombatSquad.Data;

public class CompanionRecord
{
    public int UniqueId { get; set; }
    public string Callsign { get; set; } = string.Empty;
    public int OutfitIndex { get; set; }
    public bool IsPendingRescue { get; set; }

    public int RaceIndex { get; set; } = -1;
    public SquadRole Role { get; set; } = SquadRole.Soldier;
    public SquadOrder Order { get; set; } = SquadOrder.Accompany;
    public WeaponStyle Weapon { get; set; } = WeaponStyle.RoleDefault;
    public bool HasAnchor { get; set; }
    public float AnchorX { get; set; }
    public float AnchorY { get; set; }
    public float AnchorZ { get; set; }
    public bool IsPlayerModel { get; set; }
    public int OriginCampId { get; set; } = -1;
    public bool HasSavedPos { get; set; }
    public float SavedPosX { get; set; }
    public float SavedPosY { get; set; }
    public float SavedPosZ { get; set; }
}

public class SquadSaveData
{
    public int Version { get; set; } = 4;
    public bool HasLastSleptBase { get; set; }
    public float LastSleptX { get; set; }
    public float LastSleptY { get; set; }
    public float LastSleptZ { get; set; }
    public List<int> ClaimedCampIds { get; set; } = new();
    public List<CompanionRecord> Members { get; set; } = new();
}
