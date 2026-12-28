using System.Text.Json;
using SimEngine.Events;
using SimEngine.Game.Packs;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.State.Serialization;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Units;

public sealed class GroundCombat
{
    internal static readonly StateKey Key = new("game/ground-combat");
    internal SortedDictionary<uint, int> Damaged { get; } = [];
    public int Strength(EntityId unit) => Damaged.GetValueOrDefault(unit.Value, 100);
}

internal sealed class GroundCombatCodec : IStateSectionCodec
{
    public string SectionType => "SimEngine.Game.GroundCombat.v1";
    public bool IsRequired => true;
    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(state.GetOrCreateExtension<GroundCombat>().Damaged, options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        var combat = state.GetOrCreateExtension<GroundCombat>();
        foreach (var (id, strength) in payload.Deserialize<Dictionary<uint, int>>(options)
            ?? throw new InvalidDataException("Missing ground combat state."))
        {
            if (strength is < 1 or >= 100 || !state.Entities.Has<GroundUnit>(new EntityId(id)))
                throw new InvalidDataException($"Invalid strength for unit {id}.");
            combat.Damaged.Add(id, strength);
        }
    }
}

internal sealed class GroundCombatSystem(IReadOnlyDictionary<string, GroundUnitType> types) : ISimulationSystem
{
    private sealed record Defeated(EntityId Unit) : ISimulationEvent;
    public string Name => "Ground combat";
    public string Key => "game.ground-combat.v1";
    public TickCadence Cadence => TickCadence.Hourly;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads => [ComponentStateKeys.Of<GroundUnit>(), GroundControl.Key, GroundSupply.Key, GroundCombat.Key];
    public IReadOnlyCollection<StateKey> Writes => [GroundCombat.Key];

    public void Initialize(SimulationState state, IEventBus events)
    {
        // Remove units only after all readers of this tick's positions have finished.
        events.Subscribe<Defeated>(loss =>
        {
            state.Entities.Destroy(loss.Unit);
            var control = state.GetOrCreateExtension<GroundControl>();
            control.Fronts.RemoveAll(pair => pair.Left == loss.Unit || pair.Right == loss.Unit);
            control.Defending.Remove(loss.Unit);
            state.GetOrCreateExtension<GroundSupply>().Supplied.Remove(loss.Unit);
        });
    }

    public void Execute(in SimulationContext ctx)
    {
        var state = ctx.State;
        var control = state.GetOrCreateExtension<GroundControl>();
        if (control.Fronts.Count == 0) return;
        var supply = state.GetOrCreateExtension<GroundSupply>();
        var combat = state.GetOrCreateExtension<GroundCombat>();
        var fired = new HashSet<EntityId>();
        var losses = new SortedDictionary<EntityId, int>();
        foreach (var (a, b) in control.Fronts)
        {
            Strike(a, b);
            Strike(b, a);
        }
        foreach (var (id, damage) in losses)
        {
            var strength = combat.Strength(id) - damage;
            if (strength > 0) combat.Damaged[id.Value] = strength;
            else
            {
                combat.Damaged.Remove(id.Value);
                ctx.Events.Publish(new Defeated(id));
            }
        }

        void Strike(EntityId attacker, EntityId defender)
        {
            if (!fired.Add(attacker)) return;
            var attack = types[state.Entities.GetRef<GroundUnit>(attacker).TypeId].Attack;
            if (attack == 0) return;
            var defense = types[state.Entities.GetRef<GroundUnit>(defender).TypeId].Defense;
            var power = (long)attack * (supply.IsSupplied(attacker) ? 12 : 6);
            var resistance = 6L + defense + (control.Defending.ContainsKey(defender) ? 6 : 0);
            var damage = (int)Math.Clamp(power / resistance, 1, 100);
            losses[defender] = Math.Min(100, losses.GetValueOrDefault(defender) + damage);
        }
    }
}
