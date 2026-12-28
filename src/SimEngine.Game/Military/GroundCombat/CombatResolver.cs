using SimEngine.Ids;

namespace SimEngine.Game.Units;

internal static class CombatResolver
{
    internal static IEnumerable<(EntityId Attacker, EntityId Defender)> FirstContactTargets(
        IEnumerable<(EntityId Left, EntityId Right)> fronts)
    {
        var fired = new HashSet<EntityId>();
        foreach (var (a, b) in fronts)
        {
            if (fired.Add(a)) yield return (a, b);
            if (fired.Add(b)) yield return (b, a);
        }
    }

    internal static int Damage(long power, long resistance)
    {
        if (power == 0) return 0;
        return (int)Math.Clamp(power / resistance, 1, 100);
    }
}
