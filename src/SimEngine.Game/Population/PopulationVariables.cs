using SimEngine.Game.Components;
using SimEngine.State;
using SimEngine.Systems;

namespace SimEngine.Game.Population;

public static class PopulationVariables
{
    public static Variable<long> ProvincePopulation { get; } =
        Variable.FromComponent<PopulationComponent, long>(p => p.Population);

    public static Variable<long> TotalPopulation { get; } =
        Variable.AggregateOutbound<PopulationComponent, long>(
            RelationshipLabel.Owns, 0, (sum, province) => sum + province.Population);

    public static Variable<int> BaseGrowthRateE6 { get; } =
        Variable.FromComponent<PopulationComponent, int>(p => p.GrowthRateE6);
}

public static class PopulationModifiers
{
    public static Variable<int> GrowthRateE6(params Modifier<int>[] contributions) =>
        PopulationVariables.BaseGrowthRateE6.WithModifiers(
            (rate, amount) => checked(rate + amount), contributions);
}
