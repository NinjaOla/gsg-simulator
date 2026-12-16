using SimEngine.Game.Components;
using SimEngine.State;
using SimEngine.Systems;

namespace SimEngine.Game.Economy;

public static class EconomyVariables
{
    public static Variable<long> FundsE2 { get; } =
        Variable.FromComponent<TreasuryComponent, long>(t => t.FundsE2);

    public static Variable<long> BaseMonthlyIncomeE2 { get; } =
        Variable.AggregateOutbound<EconomyComponent, long>(
            RelationshipLabel.Owns, 0, (sum, province) => sum + province.ProductionE2);
}

public static class EconomyModifiers
{
    public static Variable<long> MonthlyIncomeE2(params Modifier<long>[] contributions) =>
        EconomyVariables.BaseMonthlyIncomeE2.WithModifiers(
            (income, amount) => checked(income + amount), contributions);
}
