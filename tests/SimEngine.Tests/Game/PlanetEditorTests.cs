using System.IO.Compression;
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
        edits.Apply(edits.Current.DrawRange([new(0, 0), new(20, 20)], 2000, 200).RenameRange("Range 1", "Spine"));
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
        Assert.Throws<InvalidDataException>(() => WorldProject.Fork("divide", "again"));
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
