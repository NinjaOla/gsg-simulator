using System.IO.Compression;
using System.Text.Json;
using NetTopologySuite.Geometries;
using SimEngine.Game;
using SimEngine.Game.Seeding;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.State.Loading;
using SimEngine.WorldEditor;
using Xunit;

namespace SimEngine.Tests.Game;

/// <summary>Planets from the world editor, whose weather is simulated.</summary>
public sealed class PlanetEditorTests : IDisposable
{
    private static readonly JsonSerializerOptions WithFields = new() { IncludeFields = true };
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    private static WorldProject Tiny() => WorldProject.CreatePlanetary("tiny", 5000, 8)
        .Paint(ClimateGrid.Outline([new(-79, -20), new(70, -20), new(70, 35), new(-79, 35)]), 1)
        .Paint(ClimateGrid.Brush(116, 25, 6), null, unassigned: true);

    /// <summary>Still air that fits the terrain. Real starting weather takes minutes.</summary>
    private string StillAir(WorldProject project)
    {
        var folder = Path.Combine(_temp.FullName, Guid.NewGuid().ToString("N"));
        PlanetFiles.Write(project, Path.Combine(folder, "simulated"), null);
        var state = Path.Combine(folder, "still.state");
        StartingWeather.Make(SimulatedWeatherFiles.Read(folder, project.RadiusKm, project.Planet!.YearDays), state, new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), 0);
        return state;
    }

    [Fact]
    public void ChangedShapesKeepTheirValues()
    {
        var plate = new PlanetFeature(FeatureKind.Plate, "Edge", [new(0, 0), new(10, 0), new(20, 0)]) { Group = "SUB", Along = [10, 20, 60] };

        Assert.Equal<double>([10, 20, 60], plate.WithPoints([new(0, 5), new(10, 5), new(20, 5)]).Along.AsEnumerable());
        var shorter = plate.WithPoints([new(0, 5), new(20, 5)]);
        Assert.True(shorter.Along.IsDefaultOrEmpty);
        Assert.Equal(30, shorter.Value(FeatureType.Of(FeatureKind.Plate).Fields[0].Name));

        Assert.True(new PlanetFeature(FeatureKind.IceSheet, "Cap", [new(-180, -75), new(180, -75), new(180, -90), new(-180, -90)]).SpansMap);
        Assert.False(new PlanetFeature(FeatureKind.Lake, "Lake", [new(0, 0), new(10, 0), new(10, 10)]).SpansMap);
    }

    [Fact]
    public void WhatIsPaintedBecomesTheGroundOfTheGame()
    {
        // Cell 12 is 0 to 45 N, 45 W to 0, and cell 13 is east of it.
        var world = Tiny().AddGround(new("Glass", 0.6, 10, 2.5, false))
            .PaintSurface([11], "Glass", 1500).PaintSurface([12], null, 3000).PaintSurface([12], null, null)
            .DrawRange([new(40, -15), new(40, 30)], 5000, 400)
            .SetPlanet(400, 350, SimulatedWeatherSettings.EarthLike with { DayHours = 30, Gravity = 8 });
        var file = Path.Combine(_temp.FullName, "tiny.world.json");
        world.Save(file);
        var reopened = WorldProject.Load(file);
        var asset = WorldCatalog.ValidateStagedPack(PackExporter.Export(reopened, _temp.FullName, startingWeather: StillAir(reopened)), "tiny");

        Assert.True(asset.OnlySimulatedWeather);
        Assert.Contains(GameFeatures.SimulatedWeather, asset.FeaturesFor(false));
        var map = asset.LoadEnvironment()!;
        Assert.False(map.HasNormals);
        Assert.Equal(400, map.YearDays);
        Assert.Equal(["Coast", "Land", "Ocean"], map.Cells.Values.Select(c => c.Region).Distinct().Order());
        Assert.Contains(map.Cells.Values, c => c.Region == "Coast" && c.Provinces.IsEmpty);
        Assert.Contains("only has simulated weather", Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, new(2000, 1, 1), 1)).Message);

        var options = asset.SimulatedWeather!.Options(1, DateTime.UnixEpoch);
        Assert.Equal((5000f, 400, 30f, 8f), (options.RadiusKm, options.YearDays, options.DayHours, options.Gravity));
        var ground = new WeatherSim.World(options).Terrain;
        int Tile(double lat, double lon) => ground.TileAt((int)((lon + 180) / 360 * 768), (int)((lat + 90) / 180 * 376));
        Assert.Equal(("Glass", 1500f), (ground.GroundOf(Tile(20, -20)).Name, MathF.Round(ground.TileHeight[Tile(20, -20)])));
        Assert.Equal(("Soil", 350f), (ground.GroundOf(Tile(20, 20)).Name, MathF.Round(ground.TileHeight[Tile(20, 20)])));
        Assert.InRange(ground.TileRidge[Tile(10, 40)], 4500, 5000);
        Assert.InRange(ground.TileHeight[Tile(10, 40)], 2500, 4000);
        Assert.False(ground.TileIsLand[Tile(-40, 0)]);
        Assert.True(ground.TileIsLand[Tile(25, 116)]);
    }

    [Fact]
    public void StartingWeatherFollowsTheTerrainAndNothingElse()
    {
        var world = Tiny();
        var project = Path.Combine(_temp.FullName, "tiny.world.json");
        Assert.Contains("Preview", Assert.Throws<InvalidDataException>(() => PackExporter.Export(world, _temp.FullName)).Message);
        Assert.Null(StartingWeatherFile.Find(world, project));
        File.Copy(StillAir(world), StartingWeatherFile.PathFor(world, project));
        Assert.NotNull(StartingWeatherFile.Find(world, project));
        Assert.NotNull(StartingWeatherFile.Find(world.SetPlanet(500, 200, world.Planet!.Weather).ToggleStation(0, 12), project + ".autosave"));
        var higher = world.PaintSurface([11], null, 1500);
        Assert.Null(StartingWeatherFile.Find(higher, project));
        Assert.Contains("does not fit", Assert.Throws<InvalidDataException>(() =>
            PackExporter.Export(higher, _temp.FullName, startingWeather: StartingWeatherFile.Find(world, project))).Message);
        world.SaveCopy(Path.Combine(_temp.FullName, "copy.world.json"), project);
        Assert.NotNull(StartingWeatherFile.Find(world, Path.Combine(_temp.FullName, "copy.world.json")));
    }

    [Fact]
    public void PlanetEditsCanBeUndoneLockedAndRefused()
    {
        var edits = new WorldEdits(Tiny().CloneScenario(0, "second"));
        var before = edits.Current;
        edits.Apply(before.PaintSurface([11], "Sand", 900));
        Assert.Equal(12u, Assert.Single(edits.LastChange!.Cells));
        edits.Apply(edits.Current.DrawRange([new(0, 0), new(20, 20)], 2000, 200).ChangeRange("Range 1", new("Spine", 2000, 200, [new(0, 0), new(20, 20)])));
        Assert.Equal("Spine", Assert.Single(edits.Current.Planet!.Mountains).Name);
        Assert.True(edits.Undo());
        Assert.Empty(edits.Current.Planet!.Mountains);
        Assert.Throws<InvalidDataException>(() => edits.Current.ReplaceGrid(0, 16));
        Assert.True(edits.Undo());
        Assert.Empty(edits.Current.Planet!.Cells);
        Assert.All(edits.Current.ReplaceGrid(0, 16).Scenarios, s => Assert.Equal(16, s.Environment!.GridColumns));

        edits.SetDisplay(new(new(LayerKind.Climate, "second"), Locked: true));
        Assert.Throws<InvalidDataException>(() => edits.Current.PaintSurface([11], "Sand", null));
        Assert.Throws<InvalidDataException>(() => before.PaintSurface([11], "Unknown", null));
        Assert.Throws<InvalidDataException>(() => before.PaintSurface([11], null, 9001));
        Assert.Throws<InvalidDataException>(() => before.AddGround(Ground.Sand));
        Assert.Throws<InvalidDataException>(() => before.AddGround(new("Mirror", 0.95, 10, 1, false)));
        Assert.Throws<InvalidDataException>(() => before.DrawRange([new(0, 0)], 2000, 200));
        Assert.Throws<InvalidDataException>(() => before.SetPlanet(365, 200, before.Planet!.Weather with { AxialTilt = 80 }));
        Assert.Throws<InvalidDataException>(() => edits.Apply(edits.Current with { RadiusKm = 20_000 }));
        Assert.Throws<InvalidDataException>(() => WorldProject.Create("flat").PaintSurface([11], "Sand", null));
    }

    [Fact]
    public void EverythingDrawnReachesTheGame()
    {
        var world = Tiny().DrawRange([new(40, -15), new(40, 30)], 5000, 400);
        WorldProject Draw(FeatureKind kind, string? group, double[] along, params Coordinate[] points) =>
            world = world.AddFeature(new(kind, "", FeatureType.Of(kind).Draw(points)) { Group = group, Along = [.. along] });
        Draw(FeatureKind.GroundArea, "Sand", [], new(-60, 0), new(-50, 0), new(-50, 10));
        Draw(FeatureKind.Ridge, "Range 1", [2000, 6000], new(40, 0), new(40.5, 0));
        Draw(FeatureKind.Lake, null, [], new(-20, -10), new(0, -10), new(0, 10), new(-20, 10));
        Draw(FeatureKind.IceSheet, null, [], new(50, 20), new(65, 20), new(65, 33), new(50, 33));
        Draw(FeatureKind.HurricaneSea, null, [], new(-160, 20), new(170, 5));
        Draw(FeatureKind.CurrentFront, null, [], new(80, 30), new(100, 32));
        foreach (var part in new[] { "sinks", "returns", "warmSea", "salty" }) Draw(FeatureKind.SinkingSea, part, [], new(-120, 60), new(-90, 70));
        Draw(FeatureKind.LandBridge, null, [], new(100, 0), new(102, 1));
        Draw(FeatureKind.SeaWall, null, [], new(105, 2), new(95, 4));
        Draw(FeatureKind.QuakeZone, null, [], new(95, -30), new(130, 0));
        Draw(FeatureKind.Plate, "SUB", [], new(100, -25), new(110, -25));
        Draw(FeatureKind.Volcano, "Zone 1", [], new Coordinate(105, -20));
        world = world.SetSinking(20, 10).ChangeFeature("Zone 1", world.Planet!.Of(FeatureKind.QuakeZone).Single() with { Name = "East" })
            .ChangeRange("Range 1", world.Planet.Mountains[0] with { Name = "Spine", FootM = 400 });
        var file = Path.Combine(_temp.FullName, "tiny.world.json");
        world.Save(file);
        world = WorldProject.Load(file);
        var planet = WorldCatalog.ValidateStagedPack(PackExporter.Export(world, _temp.FullName, startingWeather: StillAir(world)), "tiny").SimulatedWeather!.Planet;

        Assert.Equal((-60f, 0f), (planet.GroundTypes.Single().Areas.Single()[0].Lon, planet.GroundTypes[0].Areas[0][0].Lat));
        Assert.Equal(("Spine", 400f), (planet.Ranges.Single().Name, planet.Ranges[0].MinElevation));
        Assert.Equal([2000f, 6000f], planet.Ranges[0].Ridge.Select(p => p.Height));
        Assert.True(planet.Ranges[0].RidgeAt(0.005f, 40.25f) > 2000);
        Assert.Equal((100f, 50f), (planet.Lakes.Single().Surface, planet.Lakes[0].Depth));
        Assert.True(planet.IceSheets.Single().Covers(25, 60, 100));
        Assert.Equal((170f, 200f, 5f, 20f), (planet.HurricaneSeas.Single().West, planet.HurricaneSeas[0].East, planet.HurricaneSeas[0].South, planet.HurricaneSeas[0].North));
        Assert.Equal(2, planet.CurrentFronts.Single().Length);
        Assert.Equal((20f, 10f, 1, 1), (planet.Sinking!.Strength, planet.Sinking.Contrast, planet.Sinking.Sinks.Length, planet.Sinking.Salty.Length));
        Assert.Equal(2, planet.LandBridges.Count);
        Assert.Equal(new(3, 95, 105), planet.SeaWalls.Single());
        Assert.InRange(planet.Edges.Count, 15, 25);
        Assert.Equal(((100f, 110f), "SUB", 40f), ((planet.Edges[0].Lon1, planet.Edges[^1].Lon2), planet.Edges[0].Kind, planet.Edges[0].Speed));
        Assert.Equal("East", Assert.Single(planet.Volcanoes).Zone.Name);
        Assert.Equal(planet.Edges.Count, planet.Zones.Single().Edges.Count);

        Assert.Empty(world.RemoveFeature(FeatureKind.QuakeZone, "East").Planet!.Of(FeatureKind.Volcano));
        Assert.Empty(world.RemoveRange("Spine").Planet!.Of(FeatureKind.Ridge));
        Assert.Empty(world.RemoveGround("Sand").Planet!.Of(FeatureKind.GroundArea));
    }

    [Fact]
    public void FeaturesWithMistakesAreRefused()
    {
        var world = Tiny();
        void Refused(string why, FeatureKind kind, string? group, params Coordinate[] points) =>
            Assert.Contains(why, Assert.Throws<InvalidDataException>(() => world.AddFeature(new(kind, "", FeatureType.Of(kind).Draw(points)) { Group = group })).Message);
        Refused("date line", FeatureKind.Lake, null, new(170, 0), new(-170, 0), new(-170, 5));
        Refused("simple polygon", FeatureKind.IceSheet, null, new(0, 0), new(10, 10), new(10, 0), new(0, 10));
        Refused("never south", FeatureKind.CurrentFront, null, new(0, 10), new(10, 5));
        Refused("Use two boxes", FeatureKind.SinkingSea, "sinks", new(170, 0), new(-170, 10));
        Refused("quake zone", FeatureKind.Volcano, null, new Coordinate(0, 0));
        Refused("mountain range", FeatureKind.Ridge, null, new(0, 0), new(1, 1));
        Refused("more points", FeatureKind.Lake, null, new Coordinate(0, 0));
        var lake = world.AddFeature(new(FeatureKind.Lake, "", FeatureType.Of(FeatureKind.Lake).Draw([new(0, 0), new(9, 0), new(9, 9)])));
        var feature = lake.Planet!.Features[0];
        Assert.Throws<InvalidDataException>(() => lake.AddFeature(feature));
        Assert.Throws<InvalidDataException>(() => lake.ChangeFeature("Lake 1", feature with { Values = feature.Values.Add("depth", 0) }));
        Assert.Throws<InvalidDataException>(() => lake.ChangeFeature("Lake 1", feature with { Name = "a,b" }));
        Assert.Throws<InvalidDataException>(() => lake.RemoveFeature(FeatureKind.Lake, "Lake 2"));

        var edits = new WorldEdits(world);
        edits.Apply(lake);
        Assert.True(edits.Undo());
        Assert.Empty(edits.Current.Planet!.Features);
        edits.SetDisplay(new(new(LayerKind.Weather, "tiny"), Locked: true));
        Assert.Throws<InvalidDataException>(() => edits.Redo());
        // Lakes are not in the terrain file, but the starting weather depends on them.
        Assert.NotEqual(StartingWeatherFile.PathFor(world, "x"), StartingWeatherFile.PathFor(lake, "x"));
    }

    [Fact]
    public void CopyOfEarthKeepsItsGround()
    {
        var earth = WorldCatalog.Find("earth-old")!;
        var file = Path.Combine(_temp.FullName, "copy.world.json");
        WorldProject.Fork(earth, "copy").Save(file);
        var project = WorldProject.Load(file);
        Assert.True(project is { Simulated: true, Planetary: false });
        var start = StartingWeatherFile.Find(project, file);
        Assert.Equal(earth.SimulatedWeather!.Start, start);

        var copy = WorldCatalog.ValidateStagedPack(PackExporter.Export(project, _temp.FullName, startingWeather: start), "copy");
        Assert.True(copy is { SupportsSimulatedWeather: true, OnlySimulatedWeather: false });
        Assert.Equal(earth.SimulatedWeather.Terrain(), copy.SimulatedWeather!.Terrain());
        Assert.Equal(earth.SimulatedWeather.Settings, copy.SimulatedWeather.Settings);
        Assert.Equal(Everything(earth.SimulatedWeather.Planet), Everything(copy.SimulatedWeather.Planet));

        // New land far out at sea, a high plateau, and nothing else.
        var island = project.Paint(ClimateGrid.Brush(-150, -35, 4), project.States[0].Id);
        var cells = island.Scenarios[0].Environment!.Cells;
        var plateau = Enumerable.Range(0, cells.Length).Where(i => cells[i].LatitudeE6 is > 20_000_000 and < 26_000_000 && cells[i].LongitudeE6 is > 5_000_000 and < 15_000_000).ToArray();
        byte[] old = earth.SimulatedWeather.Terrain(), now = PlanetFiles.Terrain(island.PaintSurface(plateau, null, 3000));
        const int width = 768, height = 376;
        int Height(byte[] map, double lat, double lon) => BitConverter.ToInt16(map, 2 * (((int)((lat + 90) / 180 * height) * width) + (int)((lon + 180) / 360 * width)));
        Assert.Equal((-3, 200), (Math.Sign(Height(old, -35, -150)) * 3, Height(now, -35, -150)));
        Assert.InRange(Height(now, 23, 10), 2900, 3000);
        var moved = new List<(double, double)>();
        for (var i = 0; i < width * height; i++)
        {
            double lat = (i / width + 0.5) * 180 / height - 90, lon = (i % width + 0.5) * 360 / width - 180;
            if (lat is > -41 and < -29 && lon is > -157 and < -143 || lat is > 16 and < 30 && lon is > 1 and < 19) continue;
            if ((old[2 * i], old[2 * i + 1], old[2 * width * height + i]) != (now[2 * i], now[2 * i + 1], now[2 * width * height + i])) moved.Add((lat, lon));
        }
        Assert.Empty(moved);

        Assert.Null(StartingWeatherFile.Find(island, file));

        static string Everything(WeatherSim.Geography.PlanetData p) => JsonSerializer.Serialize(new
        {
            p.Lakes, p.IceSheets, p.GroundTypes, p.HurricaneSeas, p.CurrentFronts, p.Sinking, p.LandBridges, p.SeaWalls, Edges = p.Edges.Select(e => e.ToString()),
            Ranges = p.Ranges.Select(r => new { r.Name, r.HalfWidthKm, r.MinElevation, r.Spine, r.Ridge }),
            Zones = p.Zones.Select(z => z.ToString()), Volcanoes = p.Volcanoes.Select(v => v.ToString()),
        }, WithFields);
    }

    [Fact]
    public void PlanetWithAveragesIsExportedWithoutSimulatedWeatherUntilItHasAStart()
    {
        // A copy of Earth with another coast is like this.
        var world = WorldProject.Create("both", 5000, 8).Paint(ClimateGrid.Brush(0, 0, 30), 1) with { Planet = new() };
        Assert.True(world is { Simulated: true, Planetary: false });
        var regional = WorldCatalog.ValidateStagedPack(PackExporter.Export(world, _temp.FullName), "both");
        Assert.Equal((false, 8 * 4), (regional.SupportsSimulatedWeather, regional.LoadEnvironment()!.Cells.Count));
        var both = WorldCatalog.ValidateStagedPack(PackExporter.Export(world, Path.Combine(_temp.FullName, "second"), startingWeather: StillAir(world)), "both");
        Assert.True(both is { SupportsSimulatedWeather: true, OnlySimulatedWeather: false });
        // The states are the land.
        Assert.Contains(both.SimulatedWeather!.Planet.LandMask, land => land);
    }

    [Fact]
    public void InstalledPlanetCanBeCopied()
    {
        var divide = WorldCatalog.Find("divide")!;
        var project = WorldProject.Fork(divide, "again");
        Assert.True(project.Planetary);
        Assert.Equal(divide.SimulatedWeather!.Terrain(), PlanetFiles.Terrain(project));
        Assert.Equal(divide.SimulatedWeather.Start, StartingWeatherFile.Find(project, "again.world.json"));
    }

    [Fact]
    public void ProjectsFromOlderVersionsLoadOrSayWhyNot()
    {
        var file = Path.Combine(_temp.FullName, "old.world.json");
        WorldProject.Create("old", columns: 8).Paint(ClimateGrid.Brush(20, 20, 10), 1).Save(file);
        var text = File.ReadAllText(file);
        var old = text.Replace("\"population\":", "\"key\":\"A1\",\"population\":", StringComparison.Ordinal)
            .Replace("\"environment\":", "\"overrides\":[],\"environment\":", StringComparison.Ordinal)
            .Replace("\"stations\":", "\"simulation\":{\"physicsFirst\":true},\"crossings\":[{\"a\":1,\"b\":2}],\"stations\":", StringComparison.Ordinal);
        Assert.NotEqual(text, old);
        File.WriteAllText(file, old);
        WorldProject.Load(file).Save(file);
        Assert.Equal(text, File.ReadAllText(file));

        Tiny().Save(file);
        text = File.ReadAllText(file);
        old = text.Replace("\"environment\":{\"version\":1", "\"environment\":{\"version\":2,\"materials\":[]", StringComparison.Ordinal);
        Assert.NotEqual(text, old);
        File.WriteAllText(file, old);
        Assert.Contains("older physical model", Assert.Throws<InvalidDataException>(() => WorldProject.Load(file)).Message);
    }

    [Fact]
    public void InstalledDivideIsWhatTheEditorExports()
    {
        var project = Path.Combine(_temp.FullName, "divide.world.json");
        Divide.Create().Save(project);
        var reopened = WorldProject.Load(project);
        var installed = Path.Combine(AppContext.BaseDirectory, "Worlds", "mods", "divide");
        var start = StartingWeatherFile.Find(reopened, project);
        Assert.StartsWith(installed, start, StringComparison.Ordinal);
        var pack = PackExporter.Export(reopened, Path.Combine(_temp.FullName, "out"), startingWeather: start);
        var files = Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(pack, f)).Order().ToArray();
        Assert.Equal(files, Directory.EnumerateFiles(installed, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(installed, f)).Order());
        foreach (var file in files) Assert.Equal(Read(Path.Combine(installed, file)), Read(Path.Combine(pack, file)));

        // Compressed files can differ between versions of .NET.
        static byte[] Read(string file)
        {
            using var stream = File.OpenRead(file);
            using Stream plain = file.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(stream, CompressionMode.Decompress) : stream;
            using var bytes = new MemoryStream();
            plain.CopyTo(bytes);
            return bytes.ToArray();
        }
    }

    [Fact]
    public async Task PreviewShowsTheWeatherOfTheGame()
    {
        var project = Divide.Create();
        var scenario = project.Scenarios[0];
        using var builder = new PreviewBuilder();
        builder.Schedule(project, scenario, new(42, 1, true) { StartingWeather = StartingWeatherFile.Find(project, "none.world.json") });
        PreviewResult? result = null;
        while (builder.Busy)
        {
            result = builder.Poll();
            await Task.Delay(20);
        }
        var preview = result!.Model!;

        var asset = WorldCatalog.Find("divide")!;
        var world = WorldCatalog.LoadWorld(asset);
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, asset);
        // Nobody asked for simulated weather, but this planet has no other.
        var definition = GameDefinition.CreateDefault(asset.WorldId, "test", WorldCatalog.ComputeContentHash(asset), asset.FeaturesFor(false));
        var engine = new SimulationEngine(new()
        {
            StartDate = new(scenario.StartDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), DefaultTickDelta = GameDefinition.DefaultTickDelta, Seed = 42,
            InitialState = state, ComponentCodecs = definition.ComponentCodecs, StateSectionCodecs = definition.StateSectionCodecs, SaveMetadata = definition.SaveMetadata,
        }, definition.Systems);
        engine.Step(TimeSpan.FromDays(1));
        var game = EnvironmentState.For(engine.State);
        Assert.Equal(288, preview.WeatherCells.Length);
        Assert.Equal(preview.LastSettledDate, game.LastSettledDate);
        foreach (var id in preview.WeatherCells) Assert.Equal(preview.Weather(id), game.Weather(id));
        Assert.Equal(preview.Exposure(1), game.Exposure(1));
        Assert.Contains(preview.WeatherCells, id => preview.Wind(id) is { } wind && Math.Abs(wind.East) + Math.Abs(wind.North) > 2);
        // Midwinter in the north: inland is far colder than the open sea at the same latitude.
        Assert.All(new uint[] { 85, 86, 87 }, id => Assert.True(preview.Weather(id).TemperatureC10 < preview.Weather(80).TemperatureC10 - 50));
    }
}

/// <summary>Beside the other tests, because simulating Earth takes long.</summary>
public sealed class EarthCopyWeatherTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    [Fact]
    public async Task CopyOfEarthHasTheSameWeatherOfBothKinds()
    {
        var earth = WorldCatalog.Find("earth-old")!;
        var copy = WorldCatalog.ValidateStagedPack(PackExporter.Export(WorldProject.Fork(earth, "copy"), _temp.FullName, startingWeather: earth.SimulatedWeather!.Start), "copy");
        var date = new DateOnly(2000, 1, 1);
        EnvironmentModel[] models = await Task.WhenAll(new[] { earth, copy }.SelectMany(a => new Func<EnvironmentModel>[]
        {
            () => new(a.LoadEnvironment()!, date, 7), () => EnvironmentModel.Simulate(a.LoadEnvironment()!, date, 7),
        }).Select(make => Task.Run(() =>
        {
            var model = make();
            model.AdvanceTo(date.AddDays(1));
            return model;
        })));
        Assert.Equal(18048, models[0].WeatherCells.Length);
        foreach (var (before, after) in new[] { (models[0], models[2]), (models[1], models[3]) })
            Assert.Equal(before.WeatherCells.Select(before.Weather), after.WeatherCells.Select(after.Weather));
        Assert.NotEqual(models[0].WeatherCells.Select(models[0].Weather), models[1].WeatherCells.Select(models[1].Weather));
    }
}
