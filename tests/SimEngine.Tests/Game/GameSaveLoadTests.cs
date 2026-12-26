using SimEngine.State.Loading;
using SimEngine.Game.Packs;
using System.Text;
using SimEngine.Game;
using SimEngine.Game.Components;
using SimEngine.Game.Seeding;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Movement;
using SimEngine.State.Serialization;
using SimEngine.Systems;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class GameSaveLoadTests
{
    private static readonly DateTimeOffset StartDate = new(1836, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly GameDefinition Definition = GameDefinition.CreateDefault(
        scenarioId: "test-scenario",
        contentVersion: "test-v1",
        contentHash: "hash-123");

    [Fact]
    public void SaveLoad_PreMovementFeatureListKeepsOriginalSystems()
    {
        var legacy = GameDefinition.CreateDefault("test", "dev", "test-hash", []);
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = StartDate,
            Seed = 42,
            SaveMetadata = legacy.SaveMetadata,
            ComponentCodecs = legacy.ComponentCodecs.Where(codec => codec is not MovementComponentCodec).ToArray(),
            StateSectionCodecs = legacy.StateSectionCodecs,
        }, legacy.Systems.Where(system => system is not MovementSystem));
        var path = Path.GetTempFileName();
        try
        {
            engine.Save(path);
            var definition = GameSaves.ReadDefinition(path);
            var restored = SimulationEngine.Load(path, definition.Systems, definition.ComponentCodecs,
                definition.StateSectionCodecs, definition.SaveMetadata);
            restored.Step();
            Assert.Equal(1, restored.TickNumber);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SaveLoad_ResumesMovementWithPartialDistanceAndZoneOrder()
    {
        var engine = CreateGameEngine();
        var id = engine.State.Entities.Create();
        var network = new MovementNetwork(MovementDomain.Space, [new(new(1), new(2), 101, 3)]);
        engine.State.Entities.Attach(id, network.Start(new(1), new(2), 20).OrderZone(2));
        engine.Step(TimeSpan.FromMinutes(17));
        var resumed = LoadFromJson(SaveToJson(engine));
        Assert.Equal(SaveToJson(engine), SaveToJson(resumed));
        engine.Step(TimeSpan.FromHours(3));
        resumed.Step(TimeSpan.FromHours(3));
        Assert.Equal(2, resumed.State.Entities.GetRef<MovementComponent>(id).Zone);
        Assert.Equal(SaveToJson(engine), SaveToJson(resumed));
    }

    [Fact]
    public void SaveLoad_RoundTripsGameComponents()
    {
        var engine = CreateGameEngine();
        engine.StepMany(31); // fire monthly systems once

        var json = SaveToJson(engine);
        var loaded = LoadFromJson(json);

        Assert.Equal(json, SaveToJson(loaded));
        Assert.Equal(engine.TickNumber, loaded.TickNumber);
        var country = loaded.State.Entities.Query<CountryComponent>().Single();
        Assert.True(loaded.State.Entities.Has<ControllableComponent>(country.Id));

        var (_, treasury) = loaded.State.Entities.Query<TreasuryComponent>().Single();
        Assert.True(treasury.FundsE2 > 0, "Treasury should have accumulated income.");

        var (_, pop) = loaded.State.Entities.Query<PopulationComponent>().First();
        Assert.True(pop.Population > 1_000_000, "Population should have grown.");
        Assert.True(loaded.State.Metadata.TryGetValue("worldName", out var worldName));
        Assert.Equal("Alpha World", worldName);
        Assert.Equal(Definition.SaveMetadata, loaded.Options.SaveMetadata);
    }

    [Fact]
    public void SaveLoad_ResumeIsDeterministic()
    {
        var continued = CreateGameEngine();
        continued.StepMany(31 * 2);

        var saveJson = SaveToJson(continued);

        continued.StepMany(31 * 3);
        var continuedJson = SaveToJson(continued);

        var resumed = LoadFromJson(saveJson);
        resumed.StepMany(31 * 3);
        var resumedJson = SaveToJson(resumed);

        Assert.Equal(continuedJson, resumedJson);
    }

    [Fact]
    public void Load_UnknownGameSection_WithoutCodecs_ThrowsInvalidDataException()
    {
        var engine = CreateGameEngine();
        var json = SaveToJson(engine);

        // Load without game codecs — should fail because game sections are unrecognised.
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.Throws<InvalidDataException>(() =>
            SimulationEngine.Load(stream, CreateSystems()));
    }

    [Fact]
    public void Load_WithGameCodecs_Succeeds()
    {
        var engine = CreateGameEngine();
        var json = SaveToJson(engine);

        var loaded = LoadFromJson(json);
        Assert.Equal(engine.TickNumber, loaded.TickNumber);
    }

    [Fact]
    public void Load_GameManifestMismatch_ThrowsInvalidDataException()
    {
        var engine = CreateGameEngine();
        var json = SaveToJson(engine);

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var mismatchedDefinition = GameDefinition.CreateDefault(
            scenarioId: "other-scenario",
            contentVersion: "test-v1",
            contentHash: "hash-123");

        Assert.Throws<InvalidDataException>(() =>
            SimulationEngine.Load(
                stream,
                CreateSystems(),
                mismatchedDefinition.ComponentCodecs,
                mismatchedDefinition.StateSectionCodecs,
                mismatchedDefinition.SaveMetadata));
    }

    private static SimulationEngine CreateGameEngine()
    {
        var state = new SimulationState();

        var province = state.Entities.Create();
        state.Entities.Attach(province, new ProvinceComponent("Alpha", Terrain.Land, 0, 0));

        var adjacencyBuilder = new AdjacencyGraph.Builder();
        adjacencyBuilder.AddProvince(ProvinceId.OfEntity(province));
        state.Adjacency = adjacencyBuilder.Build();

        var id = ProvinceId.OfEntity(province);
        GameWorldSeeder.Seed(state, new WorldLoadResult([new ProvinceSeed(id, "Alpha", Terrain.Land, 0, 0, 1_000_000)], state.Adjacency),
            [new CountryDefinition("DEU", "Germany", id, [id])], new GameRules(new DateOnly(2000, 1, 1), 5000, 100, 0));
        state.Metadata["worldName"] = "Alpha World";

        return new SimulationEngine(
            new SimulationEngineOptions
            {
                StartDate = StartDate,
                Seed = 42,
                DefaultTickDelta = TimeSpan.FromDays(1),
                EnableParallelBatches = false,
                InitialState = state,
                ComponentCodecs = Definition.ComponentCodecs,
                StateSectionCodecs = Definition.StateSectionCodecs,
                SaveMetadata = Definition.SaveMetadata,
            },
            CreateSystems());
    }

    private static ISimulationSystem[] CreateSystems() => [..Definition.Systems];

    private static string SaveToJson(SimulationEngine engine)
    {
        using var stream = new MemoryStream();
        engine.Save(stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static SimulationEngine LoadFromJson(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return SimulationEngine.Load(
            stream,
            CreateSystems(),
            Definition.ComponentCodecs,
            Definition.StateSectionCodecs,
            Definition.SaveMetadata);
    }
}


