using SimEngine;
using SimEngine.Game.Components;
using SimEngine.Game.Economy;
using SimEngine.Game.Events;
using SimEngine.State;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Systems;

public sealed class EconomySystem : ISimulationSystem
{
    public EconomySystem() : this([]) { }

    public EconomySystem(params Modifier<long>[] incomeModifiers)
    {
        MonthlyIncomeE2 = EconomyModifiers.MonthlyIncomeE2(incomeModifiers);
        Reads = [.. MonthlyIncomeE2.Reads, ComponentStateKeys.Of<CountryComponent>()];
    }

    public Variable<long> MonthlyIncomeE2 { get; }
    public string Name => "Economy";
    public string Key => "game.economy.v1";
    public TickCadence Cadence => TickCadence.Monthly;
    public int Order => 20;
    public IReadOnlyCollection<StateKey> Reads { get; }
    public IReadOnlyCollection<StateKey> Writes => [ComponentStateKeys.Of<TreasuryComponent>()];

    public void Execute(in SimulationContext ctx)
    {
        foreach (var (countryId, _) in ctx.State.Entities.Query<TreasuryComponent>())
        {
            var income = MonthlyIncomeE2.Read(ctx.State, countryId);
            ref var treasury = ref ctx.State.Entities.GetRef<TreasuryComponent>(countryId);
            treasury = treasury with { FundsE2 = treasury.FundsE2 + income };

            var tag = ctx.State.Entities.TryGet<CountryComponent>(countryId, out var country)
                ? country.Tag
                : countryId.ToString();
            ctx.Events.Publish(new IncomeCollectedEvent(countryId, tag, income, treasury.FundsE2, ctx.TickEnd));
        }
    }
}
