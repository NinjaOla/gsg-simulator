using System.Text.Json.Nodes;
using SimEngine.Game;
using SimEngine.Game.Packs;
using SimEngine.Game.Seeding;
using SimEngine.Game.Units;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State.Components;
using SimEngine.State;
using SimEngine.State.Loading;
using SimEngine.State.Movement;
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

    // Synthetic square's real map with a universe that no code knows about.
    public UniverseTests()
    {
        Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
        Write("packs/core/rules.json", """{"startDate":"2000-01-01","annualGrowthRateE6":0,"monthlyProductionE2":0,"initialTreasuryE2":0}""");
        Write("packs/test/pack.json", """{"id":"test","version":"1.0","playable":true}""");
        Write("packs/test/countries/ONE.json", """{"name":"One","capital":1}""");
        Write("packs/test/ownership.json", """{"1":"ONE"}""");
        var map = WorldCatalog.Find("test-square")!.MapPath;
        Write("packs/test/bodies/earth/map.geojson", File.ReadAllText(map));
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

    [Fact]
    public void AddingAProvinceMovesNothingElse()
    {
        const string body = "staged/bigger/bodies/earth/";
        var old = WorldCatalog.Find("earth-old")!;
        var map = File.ReadAllText(old.MapPath);
        Write("staged/bigger/pack.json", """{"id":"bigger","version":"1.0","targets":["earth-old"]}""");
        Write(body + "body.json", """{"provinces":"map.geojson"}""");
        // In the South Atlantic, off Angola.
        Write(body + "map.geojson", map[..map.LastIndexOf(']')] + """
            ,{"type":"Feature","properties":{"province_id":500000,"name":"New"},"geometry":{"type":"Polygon","coordinates":[[[8,-12],[9,-12],[9,-11],[8,-12]]]}}]}
            """);
        var library = PackLibrary.Scan(Path.Combine(AppContext.BaseDirectory, "Worlds"), Path.Combine(_root.FullName, "staged", "bigger"));
        var now = new WorldAssetInfo(library.Packs["earth-old"], library.Resolve("earth-old", "bigger"));
        Assert.Equal(["1 province added", "new map"], PackChanges.Between(old, now));

        var (before, after) = (WorldCatalog.LoadWorld(old), WorldCatalog.LoadWorld(now));
        Assert.Equal(0, after.Provinces.Single(p => p.ProvinceId.Value == 500000).InitialPopulation);
        var (oldClimate, climate) = (old.LoadEnvironment()!, now.LoadEnvironment()!);
        var (oldState, state) = (Start(old, before, oldClimate), Start(now, after, climate));
        foreach (var id in before.Provinces.Select(p => p.ProvinceId.Value).Where(id => oldClimate.Provinces.ContainsKey(id)))
        {
            Assert.Equal(oldClimate.Provinces[id].AsSpan(), climate.Provinces[id].AsSpan());
            Assert.Equal(oldClimate.ProvinceRegions[id], climate.ProvinceRegions[id]);
            Assert.Equal(oldState.GetOrCreateExtension<EnvironmentState>().Current.Exposure(id),
                state.GetOrCreateExtension<EnvironmentState>().Current.Exposure(id));
        }
        Assert.Equal(4597, climate.Provinces.Count);
        Assert.Equal(old.Countries.Select(c => (c.Tag, c.CapitalProvinceId, string.Join(' ', c.OwnedProvinceIds))),
            now.Countries.Select(c => (c.Tag, c.CapitalProvinceId, string.Join(' ', c.OwnedProvinceIds))));
        var weather = Assert.Single(climate.Provinces[500000]);
        Assert.NotEqual(ThermalSurface.Ocean, climate.Cell(weather.CellId).Surface);
        Assert.InRange(climate.Cell(weather.CellId).LongitudeE6, 5_000_000, 18_000_000);

        static SimulationState Start(WorldAssetInfo asset, WorldLoadResult world, EnvironmentMap map)
        {
            var engine = new SimulationEngine(new SimulationEngineOptions { Seed = 5, InitialState = WorldLoaders.LoadIntoState(world), StartDate = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero) },
                [new EnvironmentSystem(map)]);
            GameWorldSeeder.Seed(engine.State, world, asset);
            for (var i = 0; i < 48; i++) engine.Step();
            return engine.State;
        }
    }

    [Fact]
    public void LegacyProvinceListCannotChangeGeometryOrSeedPopulation()
    {
        Write("packs/test/bodies/earth/provinces.json", """{"1":{"population":77},"2":null,"17":{}}""");
        var world = WorldCatalog.LoadWorld(Asset);
        Assert.Equal([1u, 2u, 3u, 4u], world.Provinces.Select(p => p.ProvinceId.Value).Where(id => id < Universe.ProvincesPerBody));
        Assert.All(world.Provinces, p => Assert.Equal(0, p.InitialPopulation));
    }

    [Fact]
    public void NordicCellCentresRoundTripToHalfKilometreOffsets()
    {
        var grid = WorldCatalog.Find("earth-demo")!.ReadPopulationGrid()!;
        foreach (var cell in grid.Assignments)
        {
            var (east, north) = (cell.SourceEast, cell.SourceNorth);
            var (lon, lat) = PopulationGrid.CellCentre(east, north);
            var projected = PopulationGrid.Project(lon, lat);
            Assert.Equal(east + 0.5, projected.East, 7);
            Assert.Equal(north + 0.5, projected.North, 7);
        }
    }

    [Fact]
    public void NordicCensusCountsSharedCellsOnceWithoutAddingSettlementLabels()
    {
        var grid = WorldCatalog.Find("earth-demo")!.ReadPopulationGrid()!;
        Assert.Equal(2021, grid.Year);
        Assert.Equal(244905, grid.Assignments.Count);
        Assert.Equal(65, grid.Assignments.Select(c => c.ProvinceId).Distinct().Count());
        Assert.Equal(21285597, grid.Assignments.Sum(c => c.Residents));
        Assert.Equal(21285597, grid.Cells.Values.Sum());
        Assert.Equal(237286, grid.Cells.Count);
        // Ambiguous and distant sources both reuse an existing anchor, without creating a new square.
        foreach (var (east, north, targetEast, targetNorth) in new[] { (4080, 4349, 4080, 4351), (4859, 4074, 4827, 4069) })
        {
            var source = Assert.Single(grid.Assignments, c => (c.SourceEast, c.SourceNorth) == (east, north));
            Assert.Equal((targetEast, targetNorth), ((int)source.EastKm, (int)source.NorthKm));
            Assert.Contains(grid.Assignments, c => c != source && c.ProvinceId == source.ProvinceId &&
                c.EastKm == source.EastKm && c.NorthKm == source.NorthKm);
        }
        var moved = Assert.Single(grid.Assignments, c => (c.SourceEast, c.SourceNorth) == (4776, 4052));
        Assert.Equal(194u, moved.ProvinceId);
        Assert.Equal(6666, moved.Residents);
        Assert.False(grid.Cells.ContainsKey((4776, 4052)));
        var (lon, lat) = PopulationGrid.Unproject(moved.EastKm, moved.NorthKm);
        Assert.Equal(grid.Assignments.Where(c => (int)c.EastKm == 4777 && (int)c.NorthKm == 4052)
            .Sum(c => c.Residents), grid.ResidentsAt(lon, lat));
        Assert.Equal(11289, grid.ResidentsAt(10.75, 59.91));
        Assert.Equal(2028, grid.ResidentsAt(18.0686, 59.3293));
        Assert.Equal(1404, grid.ResidentsAt(24.9384, 60.1699));
        Assert.Equal(3, grid.ResidentsAt(25.52, 69.49));
        Assert.Null(grid.ResidentsAt(25.52, 69.52));
        Assert.Null(Asset.ReadPopulationGrid());
    }

    [Theory]
    [InlineData("4776,4052,6666,194")]
    [InlineData("4776,4052,6666,921,4777.239033,4052.632620")]
    [InlineData("4776,4052,6666,194,4777.239033,4052.632620\n4776,4052,1,194")]
    public void AssignedGridRejectsWaterWrongProvinceAndDuplicateSources(string rows)
    {
        var world = WorldCatalog.Find("earth-demo")!;
        var path = Path.Combine(_root.FullName, "bad.csv.gz");
        using (var file = File.Create(path))
        using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
        using (var writer = new StreamWriter(gzip))
            writer.WriteLine($"EPSG:3035,1000,2021,assigned-v1\n{rows}");
        Assert.Throws<InvalidDataException>(() =>
            PopulationGrid.Load(path).ValidateAssignments(path, world.PhysicalLandPath!, world.MapPath));
    }

    [Fact]
    public void EarthRealPopulationPreservesWorldwideTotalsAndPicksBothSidesOfTheDateLine()
    {
        var grid = WorldCatalog.Find("earth-real")!.ReadPopulationGrid()!;
        Assert.Equal(2025, grid.Year);
        Assert.Equal(5735, grid.ResidentsAt(139.7, 35.68));
        Assert.Equal(13653, grid.ResidentsAt(151.2, -33.87));
        Assert.Equal(2616, grid.ResidentsAt(-74, 40.71));
        Assert.Equal(7079, grid.ResidentsAt(-46.63, -23.55));
        Assert.Equal(27685, grid.ResidentsAt(31.23, 30.04));
        Assert.Equal(299, grid.ResidentsAt(179.42, -16.43));
        Assert.Equal(1388, grid.ResidentsAt(-171.75, -13.83));
        Assert.Null(grid.ResidentsAt(0, 0));
        Assert.Null(grid.ResidentsAt(25.52, 69.49));

        long total = 0;
        var counts = new int[WorldPopulationTiles.Rows * WorldPopulationTiles.Rows];
        foreach (var tile in grid.Tiles!.All)
        {
            tile.Read(counts);
            for (var i = 0; i < tile.Columns * WorldPopulationTiles.Rows; i++)
                total += counts[i];
        }
        Assert.Equal(8_196_931_816, total);
    }

    [Fact]
    public void EarthDemoConnectsNordicCorridorsAndAllowsBridgeDetours()
    {
        var next = WorldCatalog.Find("earth-demo")!;
        var router = next.LoadGroundRouter();
        var border = router.Route(new(23.3, 68.72), new(23.43, 68.58));
        Assert.NotNull(border);
        Assert.Contains(border, leg => leg.LinkId == "road:fi-join-kivilompolo");

        GroundPoint kemi = new(24.57, 65.736), tornio = new(24.178, 65.848);
        GroundPoint haparanda = new(24.118801, 65.841416);
        var crossing = router.Route(haparanda, tornio);
        Assert.NotNull(crossing);
        Assert.Contains(crossing, leg => leg.LinkId?.StartsWith("road:se-", StringComparison.Ordinal) == true);
        Assert.Contains(crossing, leg => leg.LinkId?.StartsWith("road:fi-", StringComparison.Ordinal) == true);

        Assert.False(router.Map.CanWalk(kemi, tornio));
        var direct = router.Route(kemi, tornio);
        Assert.NotNull(direct);
        var bridge = direct.First(leg => leg.LinkId != null && router.Links[leg.LinkId].Kind == "bridge").LinkId!;
        var detour = router.Route(kemi, tornio, closed: new HashSet<string> { bridge });
        Assert.NotNull(detour);
        Assert.DoesNotContain(detour, leg => leg.LinkId == bridge);
        Assert.True(detour.Sum(leg => leg.DurationTicks) > direct.Sum(leg => leg.DurationTicks));

        var supply = new SupplyNetwork(router, next.RadiusKm);
        var port = router.Links["hub:fi-ports-vuosaari"];
        var sources = new SupplySources(new HashSet<EntityId>(), [port]);
        var closed = router.Links.Keys.Where(id => id.StartsWith("road:", StringComparison.Ordinal)).ToHashSet();
        GroundPoint lulea = new(22.15, 65.58);
        Assert.True(supply.Coverage(sources, closed, 1)(lulea));
        closed.Add(port.Id);
        Assert.False(supply.Coverage(sources, closed, 1)(lulea));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarthDemoHasNordicLandAndItsOwnGlobalWeather(bool simulated)
    {
        var next = WorldCatalog.Find("earth-demo")!;
        Assert.DoesNotContain(next.PackVersions, p => p.StartsWith("earth-old@", StringComparison.Ordinal));
        var world = WorldCatalog.LoadWorld(next);
        Assert.Equal(65, world.Provinces.Count);
        Assert.All(world.Provinces, p => Assert.Equal(0, p.InitialPopulation));
        var countries = next.Countries.ToDictionary(c => c.Tag);
        Assert.Equal(15, countries["NOR"].OwnedProvinceIds.Count);
        Assert.Equal(21, countries["SWE"].OwnedProvinceIds.Count);
        Assert.Equal(29, countries["FIN"].OwnedProvinceIds.Count);
        var ground = next.LoadGroundRouter().Map;
        Assert.Contains(countries["SWE"].CapitalProvinceId, ground.ProvincesAt(new(18.0686, 59.3293)));
        Assert.Contains(countries["FIN"].CapitalProvinceId, ground.ProvincesAt(new(24.9384, 60.1699)));
        Assert.Contains(new ProvinceId(193), ground.ProvincesAt(new(18.5, 57.5))); // Gotland
        Assert.Contains(new ProvinceId(4817), ground.ProvincesAt(new(19.93, 60.1))); // Mariehamn
        Assert.False(ground.CanStand(new(27.8, 69.0))); // Inari
        Assert.True(ground.CanStand(new(12.4, 58.8)));
        Assert.True(ground.CanStand(new(14.1, 58.8)));
        Assert.False(ground.CanWalk(new(12.4, 58.8), new(14.1, 58.8))); // Vänern
        var climate = next.LoadEnvironment()!;
        Assert.Equal(world.Provinces.Select(p => p.ProvinceId.Value).Order(), climate.Provinces.Keys.Order());
        var earth = WorldCatalog.Find("earth-old")!;
        var original = earth.LoadEnvironment()!;
        Assert.Equal(original.Cells.Count, climate.Cells.Count);
        foreach (var province in countries["SWE"].OwnedProvinceIds.Concat(countries["FIN"].OwnedProvinceIds))
            Assert.Equal(original.Provinces[province.Value].AsSpan(), climate.Provinces[province.Value].AsSpan());
        Assert.Contains("earth-demo", next.SimulatedWeather!.Start);
        Assert.Equal(File.ReadAllBytes(earth.SimulatedWeather!.Start!), File.ReadAllBytes(next.SimulatedWeather.Start!));
        var definition = GameDefinition.CreateDefault(next.WorldId, "test",
            WorldCatalog.ComputeContentHash(next), next.FeaturesFor(simulatedWeather: simulated));
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, next);
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            InitialState = state, Seed = 42, StartDate = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DefaultTickDelta = GameDefinition.DefaultTickDelta,
        }, definition.Systems);
        engine.Step();
        if (simulated) Assert.NotNull(LiveWeather.For(engine.State));
        else
        {
            Assert.Null(LiveWeather.For(engine.State));
            Assert.NotNull(EnvironmentState.For(engine.State));
        }
    }

    [Theory]
    [InlineData("""{"bodies":["earth"]}""", 4596)]
    [InlineData("""{"bodies":["earth","venus"]}""", 4597)]
    public void EarthsClimateIgnoresOtherBodies(string json, int provinces)
    {
        Write("staged/planets/pack.json", """{"id":"planets","version":"1.0","targets":["earth-old"]}""");
        Write("staged/planets/universe.json", json);
        Write("staged/planets/bodies/venus/body.json", Venus);
        var library = PackLibrary.Scan(Path.Combine(AppContext.BaseDirectory, "Worlds"), Path.Combine(_root.FullName, "staged", "planets"));
        var asset = new WorldAssetInfo(library.Packs["earth-old"], library.Resolve("earth-old", "planets"));
        var world = WorldCatalog.LoadWorld(asset);
        Assert.Equal(provinces, world.Provinces.Count);
        _ = Start(world);
        Assert.Throws<InvalidDataException>(() => // a province on Earth itself must still have a climate
            Start(world with { Provinces = [.. world.Provinces, new ProvinceSeed(new ProvinceId(77777), "Forgotten", Terrain.Land, 0, 0, 0)] }));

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
    [InlineData("test-square", "null", null)]
    public void OlderEditorProjectsStillOpen(string source, string space, int? bodies)
    {
        var path = Path.Combine(_root.FullName, "old.world.json");
        WorldProject.Fork("test-square", "old").Save(path);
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
