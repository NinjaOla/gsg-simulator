using SimEngine;
using SimEngine.Game.Components;
using SimEngine.Game.Events;
using SimEngine.Game.Population;
using SimEngine.State;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Systems;

public sealed class PopulationSystem : ISimulationSystem
{
    private readonly bool _demographics;

    public PopulationSystem() : this([]) { }

    internal PopulationSystem(bool demographics) : this()
    {
        _demographics = demographics;
        if (demographics)
        {
            Reads = [.. GrowthRateE6.Reads, DemographicState.Key, CoreStateKeys.Relationships, ComponentStateKeys.Of<CountryComponent>()];
            Writes = [ComponentStateKeys.Of<PopulationComponent>(), DemographicState.Key];
        }
    }

    public PopulationSystem(params Modifier<int>[] growthModifiers)
    {
        GrowthRateE6 = PopulationModifiers.GrowthRateE6(growthModifiers);
        Reads = GrowthRateE6.Reads;
    }

    public Variable<int> GrowthRateE6 { get; }
    public string Name => "Population";
    public string Key => "game.population.v1";
    public TickCadence Cadence => TickCadence.Monthly;
    public int Order => 10;
    public IReadOnlyCollection<StateKey> Reads { get; }
    public IReadOnlyCollection<StateKey> Writes { get; } = [ComponentStateKeys.Of<PopulationComponent>()];

    public void Execute(in SimulationContext ctx)
    {
        if (_demographics)
            ctx.State.GetOrCreateExtension<DemographicState>().Settle(in ctx);
        foreach (var (id, pop) in ctx.State.Entities.Query<PopulationComponent>())
        {
            if (pop.IsProjection)
                continue;
            // Monthly growth = annual_rate / 12, all in fixed-point integer math.
            var delta = pop.Population * GrowthRateE6.Read(ctx.State, id) / 12_000_000L;
            if (delta == 0)
            {
                continue;
            }

            ref var component = ref ctx.State.Entities.GetRef<PopulationComponent>(id);
            component = component with { Population = component.Population + delta };
            ctx.Events.Publish(new PopulationChangedEvent(id, delta, component.Population, ctx.TickEnd));
        }
    }
}
