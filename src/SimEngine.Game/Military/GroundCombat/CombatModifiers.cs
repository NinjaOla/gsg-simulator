using SimEngine.Game.Packs;
using SimEngine.State.Movement;
using SimEngine.Systems;

namespace SimEngine.Game.Units;

internal static class CombatModifiers
{
    internal static Variable<long> Power(IReadOnlyDictionary<string, GroundUnitType> types) =>
        Variable.FromComponent<GroundUnit, long>(unit => types[unit.TypeId].Attack)
            .WithModifiers(static (power, factor) => power * factor,
                new Modifier<long>("supply.attack", GroundSupply.Supplied.Select(supplied => supplied ? 12L : 6L)));

    internal static Variable<long> Resistance(IReadOnlyDictionary<string, GroundUnitType> types) =>
        Variable.FromComponent<GroundUnit, long>(unit => 6L + types[unit.TypeId].Defense)
            .WithModifiers(static (resistance, bonus) => resistance + bonus,
                new Modifier<long>("control.defense", GroundControl.IsDefending.Select(defending => defending ? 6L : 0L)));
}
