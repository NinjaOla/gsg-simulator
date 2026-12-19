---
name: connected-simulation-systems
description: Connect gameplay systems in SimEngine.Game using variables, modifiers, deferred events and scheduler dependencies. Use for JSON narrative events, actions, triggers, conditions, and diagnosing tick ordering or dependency cycles.
---

# Connect simulation systems

Start with a rule that identifies the owner, input, units and timing:
**After monthly growth, Economy credits each country one extra cent per
resident of its currently owned provinces.** Population owns the count;
Economy owns the income calculation and writes the treasury. Neither system
calls the other's `Execute`.

## Choose the connection

- **Read current state:** expose a pure `Variable<T>` in the owning domain.
  Use `Variable.FromComponent` for one entity or `Variable.AggregateOutbound`
  to follow a relationship. Check which entity the caller supplies: a
  country's `TotalPopulation` is not a province's `ProvincePopulation`.
- **Influence a calculation:** pass a uniquely named `Modifier<T>` to the
  receiving system. The receiver defines the units and combination rule.
  Use `Select` to convert units without losing dependency metadata.
- **Observe a completed change:** publish a fact through `ctx.Events.Publish`
  after writing state. Dispose `engine.Events.Subscribe<TEvent>` subscriptions
  with their owner. Events flush after all systems run, so they cannot feed
  another calculation in the same tick. Use a command for a player or AI order.

## Connect a narrative event

For content-only changes, follow the [pack guide](../../../src/SimEngine.Game/data/events/README.md)
and [Olympics example](../../../src/SimEngine.Game/data/packs/olympics/events/olympics.json). Prefer existing
actions over adding a new scheduled system. Scope selects who acts or pays;
`event.publish_news` reaches everyone regardless of scope.

For a new capability, follow [EconomyActions](../../../src/SimEngine.Game/Economy/EconomyActions.cs).
Register an action to request a change, a comparison to read a variable, or
a trigger to observe a completed fact. Bind parameters at load time and stage
effects through `ActionBatch`. Add the capability to the [schema](../../../src/SimEngine.Game/data/schemas/events.schema.json)
and exercise it through a JSON pack in [NarrativeTests](../../../tests/SimEngine.Tests/Game/NarrativeTests.cs).

## Wire the rule

1. Reuse [PopulationVariables](../../../src/SimEngine.Game/Population/PopulationVariables.cs).
   `TotalPopulation` follows `Owns` from country to province, so transferring
   a province changes the next calculation without maintaining a second total.
2. In [GameDefinition.CreateDefault](../../../src/SimEngine.Game/GameDefinition.cs),
   import `SimEngine.Game.Population` and replace the existing `new EconomySystem()`
   entry with the following expression. Keep `new PopulationSystem()` registered.

   ```csharp
   new EconomySystem(new Modifier<long>(
       "population.per-resident", PopulationVariables.TotalPopulation)),
   ```

   Income uses E2 (cents), so the resident count already gives the desired
   bonus. This example is opt-in; the default game has no bonus.
3. Follow [EconomySystem](../../../src/SimEngine.Game/Economy/CollectIncome/EconomySystem.cs)
   when building a new consumer. Compose the final variable once in the
   constructor, include **its** reads plus any direct reads, and declare
   the component or relationship keys the system changes:

   ```csharp
   MonthlyIncomeE2 = EconomyModifiers.MonthlyIncomeE2(incomeModifiers);
   Reads = [.. MonthlyIncomeE2.Reads, ComponentStateKeys.Of<CountryComponent>()];
   ```

   In `Execute`, evaluate `MonthlyIncomeE2.Read(ctx.State, countryId)`.
   Reading the base variable instead would silently skip the contributions.
4. Give each new `ISimulationSystem` a unique `Name`, stable unique `Key`
   and explicit `Cadence`. For new persistent state, seed it in `GameWorldSeeder`
   and register its codec in `GameCodecs`. A derived bonus needs no saved copy.

## Check timing and behavior

The [dependency graph](../../../src/SimEngine/Systems/SystemDependencyGraph.cs)
orders a writer before a reader of the same key when both are due. It does
not force a monthly producer to run for a daily consumer. Registration order
does not establish a dependency, and independent systems may run in parallel.
If each system needs the other's new value, decide which input should come
from a previous tick or combine the calculation under one owner. Changing
`Order` or omitting a read does not resolve that feedback loop.

Adapt [FeatureContractTests](../../../tests/SimEngine.Tests/Game/FeatureContractTests.cs):

1. Register the consumer first and assert that its graph dependencies include
   the producer. Step across the actual cadence boundary.
2. Assert the resulting state, not just the graph. With 50 cents base income
   and growth from 1,000 to 1,001 residents, expect 1,051 cents, not 1,050.
   Check that observers see the completed treasury update.
3. Remove ownership and verify the contribution disappears. Check the
   unmodified base value and the no-modifier case separately.

Run from the repository root:

```sh
dotnet test tests/SimEngine.Tests --filter FullyQualifiedName~FeatureContractTests
```
