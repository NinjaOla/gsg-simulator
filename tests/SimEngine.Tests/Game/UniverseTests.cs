using System.Text.Json.Nodes;
using SimEngine.Game.Packs;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State.Components;
using SimEngine.State.Loading;
using SimEngine.WorldEditor;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class UniverseTests : IDisposable
{
    private const string Venus = """
        {"name":"Venus","radiusKm":6052,"look":{"position":[0,0,60],"low":"#8A6A3A","high":"#E8D2A0"}}
        """;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(true);

    // Grid 4's real map with a universe that no code knows about.
    public UniverseTests()
    {
        Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
        Write("packs/core/rules.json", """{"startDate":"2000-01-01","annualGrowthRateE6":0,"monthlyProductionE2":0,"initialTreasuryE2":0}""");
        Write("packs/test/pack.json", """{"id":"test","version":"1.0","playable":true}""");
        Write("packs/test/countries/ONE.json", """{"name":"One","capital":1}""");
        Write("packs/test/ownership.json", """{"1":"ONE"}""");
        Write("packs/test/bodies/earth/map.geojson", File.ReadAllText(WorldCatalog.Find("grid4")!.MapPath));
        Write("packs/test/universe.json", """
            {"home":"earth","bodies":["venus","earth"],
             "lanes":{"earth-venus":{"from":"earth","to":"venus","distanceKm":41000000,"zones":4}}}
            """);
        Write("packs/test/bodies/earth/body.json", """{"name":"Earth","gateway":1,"radiusKm":6371,"provinces":"map.geojson"}""");
        Write("packs/test/bodies/venus/body.json", Venus);
    }

    private WorldAssetInfo Asset => Assert.Single(WorldCatalog.Browse(_root.FullName));

    [Fact]
    public void NewBodyNeedsOnlyFiles()
    {
        var asset = Asset;
        var universe = asset.Universe;
        var world = WorldCatalog.LoadWorld(asset);
        Assert.Equal(["earth", "venus"], universe.Bodies.Select(b => b.Id)); // home first: it is the globe with the map
        Assert.Equal("Venus", Assert.Single(world.Provinces, p => p.ProvinceId == universe.Gateway("venus")).Name);
        Assert.Empty(world.Adjacency.NeighborsOf(universe.Gateway("venus")));
        Assert.Equal(4, universe.Network.Start(universe.Gateway("venus"), universe.Gateway("earth"), 1).CurrentLink.Zones);
    }

    [Theory]
    [InlineData("""{"bodies":["earth"]}""", 4596)]
    [InlineData("""{"bodies":["earth","venus"]}""", 4597)]
    public void EarthsClimateIgnoresOtherBodies(string json, int provinces)
    {
        Write("staged/planets/pack.json", """{"id":"planets","version":"1.0","targets":["earth"]}""");
        Write("staged/planets/universe.json", json);
        Write("staged/planets/bodies/venus/body.json", Venus);
        var library = PackLibrary.Scan(Path.Combine(AppContext.BaseDirectory, "Worlds"), Path.Combine(_root.FullName, "staged", "planets"));
        var asset = new WorldAssetInfo(library.Packs["earth"], library.Resolve("earth", "planets"));
        var world = WorldCatalog.LoadWorld(asset);
        Assert.Equal(provinces, world.Provinces.Count);
        _ = Start(world);
        Assert.Throws<InvalidDataException>(() => // a province on Earth itself must still have a climate
            Start(world with { Provinces = [.. world.Provinces, new ProvinceSeed(new ProvinceId(4597), "Forgotten", Terrain.Land, 0, 0, 0)] }));

        SimulationEngine Start(WorldLoadResult loaded) => new(new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Seed = 1,
            InitialState = WorldLoaders.LoadIntoState(loaded),
        }, [new EnvironmentSystem(asset.LoadEnvironment()!)]);
    }

    [Fact]
    public void RemovingABodyFromTheListAlsoRemovesItsLanes()
    {
        Write("packs/test/universe.json", """
            {"home":"earth","bodies":["earth"],
             "lanes":{"earth-venus":{"from":"earth","to":"venus","distanceKm":41000000,"zones":4}}}
            """);
        var asset = Asset;
        var world = WorldCatalog.LoadWorld(asset);
        Assert.Single(asset.Universe.Bodies);
        Assert.Equal(4, world.Provinces.Count);
        Assert.Empty(asset.UniverseFiles.Universe.Lanes!);
    }

    [Fact]
    public void OnlySimulationDataChangesTheContentHash()
    {
        var before = WorldCatalog.ComputeContentHash(Asset);
        Write("packs/test/bodies/venus/body.json", Venus.Replace("#8A6A3A", "#000000"));
        Assert.Equal(before, WorldCatalog.ComputeContentHash(Asset));
        Write("packs/test/bodies/venus/body.json", Venus.Replace("6052", "6000"));
        Assert.NotEqual(before, WorldCatalog.ComputeContentHash(Asset));
    }

    [Theory]
    [InlineData("universe.json", """{"home":"venus","bodies":["earth"]}""", "home")]
    [InlineData("universe.json", """{"home":"earth","bodies":["earth","pluto"]}""", "pluto")]
    [InlineData("universe.json", """{"home":"earth","bodies":["earth"],"lanes":{"x":{"from":"earth","to":"vnus","distanceKm":1,"zones":1}}}""", "vnus")]
    [InlineData("bodies/venus/body.json", """{"name":"Venus","radiusKm":6052}""", "look")]
    [InlineData("bodies/venus/body.json", """{"name":"Venus","gateway":2,"radiusKm":6052,"look":{"position":[0,0,60],"low":"#8A6A3A","high":"#E8D2A0"}}""", "gateway")]
    [InlineData("bodies/venus/body.json", """{"name":"Venus","radiusKm":6052,"look":{"position":[0,0,60],"low":"red","high":"#E8D2A0"}}""", "#RRGGBB")]
    [InlineData("bodies/earth/body.json", """{"name":"Earth","gateway":1,"radiusKm":0,"provinces":"map.geojson"}""", "radiusKm")]
    public void MistakesAreNamed(string file, string json, string expected)
    {
        Write($"packs/test/{file}", json);
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => Asset).Message);
    }

    [Fact]
    public void EditorCopiesTheUniverse()
    {
        var project = WorldProject.Fork(Asset, "copy");
        Assert.Equal(5u, project.NextId);
        var saved = Path.Combine(_root.FullName, "copy.world.json");
        project.Save(saved);
        var output = PackExporter.Export(WorldProject.Load(saved), Path.Combine(_root.FullName, "out"), _root.FullName);
        var copied = WorldCatalog.ValidateStagedPack(output, "copy", _root.FullName).UniverseFiles;
        Assert.Equal(["venus", "earth"], copied.Universe.Bodies);
        Assert.Equal("#8A6A3A", copied.Bodies["venus"].Look!.Low);
        Assert.Contains("earth-venus", copied.Universe.Lanes!.Keys);
    }

    [Theory]
    [InlineData("world_admin1", """{"bodies":[],"lanes":[]}""", 3)]
    [InlineData("grid4", "null", null)]
    public void OlderEditorProjectsStillOpen(string source, string space, int? bodies)
    {
        var path = Path.Combine(_root.FullName, "old.world.json");
        WorldProject.Fork("grid4", "old").Save(path);
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json.Remove("universe");
        json["source"] = source;
        json["space"] = JsonNode.Parse(space);
        File.WriteAllText(path, json.ToJsonString());
        Assert.Equal(bodies, WorldProject.Load(path).Universe?.Bodies.Count);
    }

    private void Write(string name, string contents)
    {
        var path = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }
}
