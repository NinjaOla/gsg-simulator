using SimEngine.Game.Components;
using SimEngine.Game.Economy;
using SimEngine.Game.Events;
using SimEngine.Game.Population;
using SimEngine.Game.Systems;
using SimEngine.State;
using SimEngine.Systems;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class FeatureContractTests
{
    [Fact]
    public void IncomeReadsUpdatedPopulationAndEventsObserveCompletedTick()
    {
        var state = new SimulationState();
        var country = state.Entities.Create();
        state.Entities.Attach(country, new TreasuryComponent(0));
        var province = state.Entities.Create();
        state.Entities.Attach(province, new EconomyComponent(50));
        state.Entities.Attach(province, new PopulationComponent(1_000, 0));
        state.Relationships.Add(country, RelationshipLabel.Owns, province);

        var growth = new PopulationSystem(new Modifier<int>("bonus",
            PopulationVariables.ProvincePopulation.Select(n => n >= 1_000 ? 12_000 : 0)));
        var economy = new EconomySystem(new Modifier<long>("per-capita", PopulationVariables.TotalPopulation));
        ISimulationSystem[] systems = [economy, growth];
        Assert.Contains(growth.Name, SystemDependencyGraph.Build(systems).Dependencies[economy.Name]);

        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(1836, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Seed = 1,
            InitialState = state,
        }, systems);
        var changes = new List<PopulationChangedEvent>();
        var incomes = new List<IncomeCollectedEvent>();
        using var populationSubscription = engine.Events.Subscribe<PopulationChangedEvent>(change =>
        {
            changes.Add(change);
            Assert.Equal(1_051, EconomyVariables.FundsE2.Read(state, country));
        });
        using var incomeSubscription = engine.Events.Subscribe<IncomeCollectedEvent>(incomes.Add);

        engine.StepMany(31);

        var change = Assert.Single(changes);
        Assert.Equal(province, change.Province);
        Assert.Equal(1, change.Delta);
        Assert.Equal(1_001, change.Population);
        Assert.Equal(1_051, Assert.Single(incomes).IncomeE2);
        Assert.Equal(0, PopulationVariables.BaseGrowthRateE6.Read(state, province));
        Assert.Equal(50, EconomyVariables.BaseMonthlyIncomeE2.Read(state, country));

        state.Relationships.Remove(country, RelationshipLabel.Owns, province);
        Assert.Equal(0, economy.MonthlyIncomeE2.Read(state, country));
    }

    [Fact]
    public void ModifiersUseOrdinalSourceOrderAndRejectDuplicates()
    {
        var state = new SimulationState();
        var id = state.Entities.Create();
        state.Entities.Attach(id, new TreasuryComponent(1));
        var funds = EconomyVariables.FundsE2;
        var a = new Modifier<long>("a", funds.Select(n => n * 2));
        var b = new Modifier<long>("b", funds.Select(n => n * 3));

        var result = funds.WithModifiers((value, digit) => value * 10 + digit, b, a);

        Assert.Equal(123, result.Read(state, id));
        Assert.Throws<ArgumentException>(() => EconomyModifiers.MonthlyIncomeE2(a, a));
    }
}
