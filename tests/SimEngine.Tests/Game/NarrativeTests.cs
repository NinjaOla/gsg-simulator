using SimEngine.Game;
using SimEngine.Game.Components;
using SimEngine.Game.Narrative;
using SimEngine.Game.Serialization;
using SimEngine.Game.Systems;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.Systems;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class NarrativeTests
{
    private static readonly DateTimeOffset Start = new(1837, 12, 31, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OlympicsAlternateAndOnlyTheAnnouncedHostPaysAcrossSaveLoad()
    {
        var definition = GameDefinition.CreateDefault("test-square", "dev", "test");
        var engine = Create(definition.Systems);
        var a = Country(engine, "Alpha");
        var b = Country(engine, "Beta");
        var broadcasts = new List<NarrativeNews>();
        using var subscription = engine.Events.Subscribe<NarrativeNews>(broadcasts.Add);
        engine.Step();
        var first = Assert.Single(broadcasts);
        Assert.Equal("olympics.winter", first.Key);
        var host = first.Arguments.Tag == "Alpha" ? a : b;
        Assert.Equal(engine.State.Entities.GetRef<CountryComponent>(host).DisplayName, first.Arguments.Country);
        Assert.Equal(0, first.Arguments.FundsE2);
        Assert.Equal(-50_000, Funds(engine, host));
        Assert.Equal(0, Funds(engine, host == a ? b : a));

        engine.Step(TimeSpan.FromDays(365));
        Assert.Single(broadcasts);
        var loaded = Reload(engine, definition.Systems);
        engine.Step(TimeSpan.FromDays(365));
        loaded.Step(TimeSpan.FromDays(365));
        Assert.Equal(2, broadcasts.Count);
        Assert.Equal("olympics.summer", broadcasts[1].Key);
        Assert.Equal(broadcasts, NarrativeState.For(loaded.State).News);
        Assert.Equal(-100_000, Funds(loaded, a) + Funds(loaded, b));
        Assert.Equal(Funds(engine, a), Funds(loaded, a));
    }

    private const string DecisionPack = """
        {
          "schemaVersion": 1,
          "events": [
            {
              "id": "offer", "trigger": { "type": "yearly" },
              "conditions": { "type": "economy.funds", "operator": "gte", "value": 0 },
              "text": "question", "timeoutDays": 2, "defaultOption": "no",
              "options": [
                { "id": "yes", "text": "yes", "effects": [
                  { "type": "economy.change_funds", "amountE2": -150 },
                  { "type": "event.set_flag", "flag": "paid" },
                  { "type": "event.schedule", "event": "result", "delayDays": 2 }
                ] },
                { "id": "no", "text": "no", "aiWeight": 0, "effects": [] }
              ]
            },
            {
              "id": "result", "trigger": { "type": "triggered_only" },
              "conditions": { "type": "event.has_flag", "flag": "paid" },
              "effects": [{ "type": "event.publish_news", "text": "news" }]
            }
          ]
        }
        """;

    [Fact]
    public void DecisionAndFollowUpSurviveReloadAndRejectForeignAndDuplicateChoices()
    {
        ISimulationSystem[] systems = [new NarrativeSystem(Load(DecisionPack))];
        var engine = Create(systems);
        var a = Country(engine, "Alpha");
        var b = Country(engine, "Beta");
        NarrativeState.For(engine.State).PlayerCountries.UnionWith([a.Value, b.Value]);
        engine.Step();
        engine = Reload(engine, systems);
        var state = NarrativeState.For(engine.State);
        state.PlayerCountries.UnionWith([a.Value, b.Value]);
        var decision = Assert.Single(state.Pending, item => item.CountryId == a.Value);
        var command = new ChooseEventOptionCommand(a, decision.InstanceId, "yes");
        Assert.NotNull(engine.ValidateCommand(command with { Issuer = b }));
        Assert.NotNull(engine.ValidateCommand(command with { OptionId = "bad" }));
        var failures = new List<EntityCommandRejected>();
        using var subscription = engine.Events.Subscribe<EntityCommandRejected>(failures.Add);
        engine.EnqueueCommand(command);
        engine.EnqueueCommand(command);
        engine.Step();
        Assert.Single(failures);
        Assert.Equal(-150, Funds(engine, a));
        Assert.NotNull(engine.ValidateCommand(command));

        engine = Reload(engine, systems);
        state = NarrativeState.For(engine.State);
        state.PlayerCountries.Add(b.Value);
        engine.Step();
        Assert.Empty(state.Pending);
        Assert.Empty(state.News);
        Assert.Equal(0, Funds(engine, b));
        engine.Step();
        var news = Assert.Single(state.News);
        Assert.Equal("news", news.Key);
        Assert.Equal("Alpha", news.Arguments.Country);
        Assert.Equal(-150, news.Arguments.FundsE2);
    }

    [Fact]
    public void IncomeFactIsDeferredAndAiUsesTheSameEffects()
    {
        var pack = DecisionPack.Replace("yearly", "economy.income_collected", StringComparison.Ordinal);
        ISimulationSystem[] systems = [new EconomySystem(), new NarrativeSystem(Load(pack))];
        var engine = Create(systems);
        var country = Country(engine, "Alpha");
        engine.Step();
        Assert.Equal(0, Funds(engine, country));
        engine = Reload(engine, systems);
        engine.Step();
        Assert.Equal(-150, Funds(engine, country));
        Assert.Empty(NarrativeState.For(engine.State).Pending);
    }

    [Fact]
    public void DecisionsKeepArgumentsFromOpeningAcrossReload()
    {
        var system = new NarrativeSystem(Load(DecisionPack));
        Assert.Contains(CoreStateKeys.Relationships, system.Reads);
        var engine = Create([system]);
        var id = Country(engine, "Alpha");
        engine.State.Entities.GetRef<TreasuryComponent>(id) = new TreasuryComponent(123);
        var state = NarrativeState.For(engine.State);
        state.PlayerCountries.Add(id.Value);
        engine.Step();
        engine.State.Entities.GetRef<TreasuryComponent>(id) = new TreasuryComponent(456);
        var decision = Assert.Single(NarrativeState.For(Reload(engine, [system]).State).Pending);
        Assert.Equal("question", decision.Key);
        Assert.Equal("yes", decision.Options["yes"]);
        Assert.Equal(123, decision.Arguments.FundsE2);
    }

    [Theory]
    [InlineData("economy.change_funds", "unknown.action")]
    [InlineData("\"event\": \"result\"", "\"event\": \"unknown\"")]
    [InlineData("\"delayDays\": 2", "\"delayDays\": 0")]
    [InlineData("\"defaultOption\": \"no\"", "\"defaultOption\": \"unknown\"")]
    public void InvalidPacksFailBeforeSimulation(string original, string replacement) =>
        Assert.Throws<InvalidDataException>(() => Load(DecisionPack.Replace(original, replacement, StringComparison.Ordinal)));

    private static EventCatalog Load(string json)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            return EventCatalog.Load([path]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static SimulationEngine Create(IReadOnlyList<ISimulationSystem> systems) =>
        new(new SimulationEngineOptions
        {
            Seed = 37,
            StartDate = Start,
            ComponentCodecs = GameCodecs.All,
            StateSectionCodecs = [new NarrativeCodec()]
        }, systems);

    private static SimulationEngine Reload(SimulationEngine engine, IReadOnlyList<ISimulationSystem> systems)
    {
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        return SimulationEngine.Load(stream, systems, GameCodecs.All, engine.Options.StateSectionCodecs);
    }

    private static EntityId Country(SimulationEngine engine, string name)
    {
        var entities = engine.State.Entities;
        var id = entities.Create();
        entities.Attach(id, new CountryComponent(name, name));
        entities.Attach(id, new TreasuryComponent(0));
        entities.Attach(id, new ControllableComponent());
        return id;
    }

    private static long Funds(SimulationEngine engine, EntityId id) =>
        engine.State.Entities.GetRef<TreasuryComponent>(id).FundsE2;
}
