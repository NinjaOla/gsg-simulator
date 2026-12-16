using SimEngine.Game.Components;
using SimEngine.Game.Events;
using SimEngine.Game.Narrative;
using SimEngine.State;

namespace SimEngine.Game.Economy;

internal static class EconomyActions
{
    public static void Register(GameplayRegistry registry)
    {
        registry.Comparison("economy.funds", EconomyVariables.FundsE2);
        registry.Trigger<IncomeCollectedEvent>("economy.income_collected", income => income.Country);
        registry.Action("economy.change_funds", json =>
        {
            GameplayRegistry.Fields(json, "amountE2");
            var amount = json.GetProperty("amountE2").GetInt64();
            return batch => batch.Update<TreasuryComponent>(treasury =>
                treasury with { FundsE2 = checked(treasury.FundsE2 + amount) });
        }, ComponentStateKeys.Of<TreasuryComponent>());
    }
}
