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
    public PopulationSystem() : this([]) { }

    public PopulationSystem(params Modifier<int>[] growthModifiers)
    {
        GrowthRateE6 = PopulationModifiers.GrowthRateE6(growthModifiers);
    }

    public Variable<int> GrowthRateE6 { get; }
    public string Name => "Population";
    public string Key => "game.population.v1";
    public TickCadence Cadence => TickCadence.Monthly;
    public int Order => 10;
    public IReadOnlyCollection<StateKey> Reads => GrowthRateE6.Reads;
    public IReadOnlyCollection<StateKey> Writes => [ComponentStateKeys.Of<PopulationComponent>()];

    public void Execute(in SimulationContext ctx)
    {
        foreach (var (id, pop) in ctx.State.Entities.Query<PopulationComponent>())
        {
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
