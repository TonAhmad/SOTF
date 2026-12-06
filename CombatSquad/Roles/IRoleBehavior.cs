using CombatSquad.Core;
using CombatSquad.Data;

namespace CombatSquad.Roles;

public interface IRoleBehavior
{
    SquadRole Role { get; }
    bool Tick(CompanionMember member, float dt);
}
