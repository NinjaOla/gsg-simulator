using SimEngine.Ids;

namespace SimEngine.Game.Units;

internal static class HostilityRules
{
    internal static bool AreEnemies(EntityId left, EntityId right) => left != right;
}
