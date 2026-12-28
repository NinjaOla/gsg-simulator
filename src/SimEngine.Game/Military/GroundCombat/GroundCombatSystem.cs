using SimEngine.Events;
using SimEngine.Game.Packs;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Units;

public sealed class GroundCombat
{
    internal static readonly StateKey Key = new("game/ground-combat");
    internal SortedDictionary<uint, int> Damaged { get; } = [];
    public int Strength(EntityId unit) => Damaged.GetValueOrDefault(unit.Value, 100);
}

internal sealed class GroundCombatSystem : ISimulationSystem
{
    private readonly Variable<long> _power;
    private readonly Variable<long> _resistance;

    internal GroundCombatSystem(IReadOnlyDictionary<string, GroundUnitType> types)
    {
        _power = CombatModifiers.Power(types);
        _resistance = CombatModifiers.Resistance(types);
        Reads = [.. _power.Reads.Union(_resistance.Reads).Union([GroundControl.Key, GroundCombat.Key])];
    }

    public string Name => "Ground combat";
    public string Key => "game.ground-combat.v1";
    public TickCadence Cadence => TickCadence.Hourly;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads { get; }
    public IReadOnlyCollection<StateKey> Writes => [GroundCombat.Key];

    public void Initialize(SimulationState state, IEventBus events) =>
        UnitLifecycle.Initialize(state, events);

    public void Execute(in SimulationContext ctx)
    {
        var state = ctx.State;
        var control = state.GetOrCreateExtension<GroundControl>();
        if (control.Fronts.Count == 0) return;
        var combat = state.GetOrCreateExtension<GroundCombat>();
        var losses = new SortedDictionary<EntityId, int>();
        foreach (var (attacker, defender) in CombatResolver.FirstContactTargets(control.Fronts))
        {
            var power = _power.Read(state, attacker);
            var damage = CombatResolver.Damage(power, _resistance.Read(state, defender));
            if (damage > 0)
                losses[defender] = Math.Min(100, losses.GetValueOrDefault(defender) + damage);
        }

        // Resolve every strike before applying casualties, including mutual defeats.
        foreach (var (id, damage) in losses)
        {
            var strength = combat.Strength(id) - damage;
            if (strength > 0) combat.Damaged[id.Value] = strength;
            else
            {
                combat.Damaged.Remove(id.Value);
                ctx.Events.Publish(new UnitDefeated(id));
            }
        }
    }
}
