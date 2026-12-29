using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.WorldEditor;
using Xunit;

namespace SimEngine.Tests.Game;

/// <summary>Climate zones and weather layers in the world editor.</summary>
public sealed class RegionalEditorTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    private static decimal[] Year(decimal value) => [.. Enumerable.Repeat(value, 12)];
    private static readonly decimal[] Summer = [0, 0, 0, 0, 0, 1, 1, 1, 0, 0, 0, 0];
    private static float[][] Box(float south, float north, float west, float east) => [[south, west], [south, east], [north, east], [north, west]];

    /// <summary>Cells of 15 degrees, with land from 30 S to 30 N around the zero meridian.</summary>
    private static WorldProject World() => WorldProject.Create("dry", 6371, 24).Paint(ClimateGrid.Brush(0, 0, 30), 1);

    private WorldAssetInfo Export(WorldProject world, string id = "dry", string? folder = null)
    {
        var file = Path.Combine(_temp.FullName, "test.world.json");
        world.Save(file);
        return WorldCatalog.ValidateStagedPack(PackExporter.Export(WorldProject.Load(file), Path.Combine(_temp.FullName, folder ?? "out")), id);
    }

    private static ImmutableArray<MonthlyNormal> At(EnvironmentMap map, double lat, double lon) => map.Region(map.WeatherCells[map.WeatherCellIndex(lon, lat)]).Months;

    [Fact]
    public void PaintedCellsFollowTheirZone()
    {
        var world = World();
        var cells = world.Scenarios[0].Environment!.Cells;
        int north = 12 + 24 * 5, south = 12 + 24 * 6;
        Assert.True(cells[north].LatitudeE6 > 0 && cells[south].LatitudeE6 < 0);
        world = world.SetZone(0, null, "Baked", new() { Color = "#FF0000", Surface = ThermalSurface.Desert, TemperatureC = [.. Summer.Select(v => v * 40)], RainMm = Year(1) })
            .PaintZone(0, [north, south], "Baked");
        // A zone with only rain keeps the temperature of the cell.
        world = world.SetZone(0, null, "Wet", new() { RainMm = Year(400) }).PaintZone(0, [south + 1], "Wet");
        world = world.SetZone(0, "Baked", "Oven", world.Scenarios[0].Environment!.ClimateZones!["Baked"] with { TemperatureC = [.. Summer.Select(v => v * 50)] });

        var map = Export(world).LoadEnvironment()!;
        Assert.Equal((500, 0), (At(map, 7, 7)[6].TemperatureC10, At(map, 7, 7)[0].TemperatureC10));
        Assert.Equal((0, 500), (At(map, -7, 7)[6].TemperatureC10, At(map, -7, 7)[0].TemperatureC10));
        Assert.Equal((150, 4000), (At(map, -7, 22)[0].TemperatureC10, At(map, -7, 22)[0].PrecipitationMm10));
        Assert.Equal(("Oven", ThermalSurface.Desert), (map.Cells[(uint)north + 1].Region, map.Cells[(uint)north + 1].Surface));

        // The zone that a new world is made of can be changed too, and painted averages stay when a zone goes.
        var cool = world.SetZone(0, "Oceanic", "Oceanic", world.Scenarios[0].Environment!.ClimateZones!["Oceanic"] with { TemperatureC = Year(3) }).RemoveZone(0, "Oven");
        map = Export(cool, folder: "cool").LoadEnvironment()!;
        Assert.Equal((30, 500), (At(map, 7, -7)[0].TemperatureC10, At(map, 7, 7)[6].TemperatureC10));
        Assert.DoesNotContain("Oven", map.ClimateZones!.Keys);
    }

    [Fact]
    public void AreasAndLayersReachTheGame()
    {
        var world = World();
        world = world.SetZone(0, "Tundra", "Tundra", world.Scenarios[0].Environment!.ClimateZones!["Tundra"] with { Areas = [Box(0, 15, 0, 15)] })
            .SetWeatherLayer(0, null, "Summer rain", new(new(RainChance: 0.3m), [Box(-20, 0, -20, 20)], 500, new(Months: Summer)))
            .SetWeatherLayer(0, null, "Warming", new(new(TemperatureC: 2)));
        var asset = Export(world);
        Assert.Equal(["Summer rain", "Warming"], asset.WeatherLayers.Keys);
        var map = asset.LoadEnvironment()!;
        Assert.Equal(-40, At(map, 7, 7)[0].TemperatureC10);
        Assert.Equal(150, At(map, 7, -7)[0].TemperatureC10);
        Assert.Equal(2000, new EnvironmentModel(map, new(2000, 1, 1), 1).Inspect(map.WeatherCells[map.WeatherCellIndex(7, 7)]).Raw.MeanTemperatureMC);

        // The preview of the editor shows the same.
        var shown = ClimateGrid.Resolve(world, world.Scenarios[0])!.WithRegional(world.Scenarios[0].WeatherLayers, world.RadiusKm);
        Assert.Equal(map.Cells.Values.Select(c => (c.CellId, c.Region)).Order(), shown.Cells.Select(c => (c.CellId, c.Region)).Order());
        Assert.Equal(["Summer rain", "Warming"], shown.Layers.Select(l => l.Id));
    }

    [Fact]
    public void AnotherScenarioHasOnlyItsOwnZonesAndLayers()
    {
        foreach (var planet in new[] { null, new PlanetSpec() })
        {
            var world = World() with { Planet = planet };
            world = world.SetZone(0, "Tundra", "Tundra", world.Scenarios[0].Environment!.ClimateZones!["Tundra"] with { Areas = [Box(0, 15, 0, 15)] })
                .SetWeatherLayer(0, null, "Storms", new(new(StormRainMm: 40, TemperatureC: 1), [Box(-20, 20, -20, 20)], 0, new(ChancePerMonth: Year(1), Days: [1, 3], RadiusKm: 900)))
                .SetWeatherLayer(0, null, "Warming", new(new(TemperatureC: 2)))
                .CloneScenario(0, "second");
            var zones = world.Scenarios[1].Environment!.ClimateZones!;
            world = world.SetZone(1, "Tundra", "Tundra", zones["Tundra"] with { Areas = null }).RemoveZone(1, "Cold desert")
                .RemoveWeatherLayer(1, "Warming").SetWeatherLayer(1, "Storms", "Storms", new(new(RainAmount: 1), When: new(SwingDays: 9)));
            var folder = planet == null ? "one" : "two";
            Assert.Equal(-40, At(Export(world, folder: folder).LoadEnvironment()!, 7, 7)[0].TemperatureC10);
            var second = WorldCatalog.ValidateStagedPack(Path.Combine(_temp.FullName, folder, "dry"), "second");
            Assert.Equal(150, At(second.LoadEnvironment()!, 7, 7)[0].TemperatureC10);
            Assert.Equal(["Hot desert", "Oceanic", "Tropical rainforest", "Tundra"], second.LoadEnvironment()!.ClimateZones!.Keys.Order());
            var layer = Assert.Single(second.WeatherLayers).Value;
            Assert.Equal((new LayerForce(RainAmount: 1), null, 9), (layer.Force, layer.Areas, layer.When!.SwingDays));
            Assert.Null(layer.When.ChancePerMonth);
        }
    }

    [Fact]
    public void CopyOfEarthKeepsItsZonesAndLayers()
    {
        var earth = WorldCatalog.Find("earth-old")!;
        var project = WorldProject.Fork(earth, "copy");
        Assert.Equal(earth.WeatherLayers.Keys, project.Scenarios[0].WeatherLayers!.Keys);
        project = project.RemoveWeatherLayer(0, "Gulf hurricanes");
        var copy = Export(project, "copy");
        Assert.Equal(earth.WeatherLayers.Keys.Skip(1), copy.WeatherLayers.Keys);
        var (before, after) = (earth.ReadEnvironment()!, copy.ReadEnvironment()!);
        Assert.Equal(before.Normals.SelectMany(n => n.Months), after.Normals.SelectMany(n => n.Months));
        Assert.Equal(before.Cells.Select(c => (c.Region, c.Surface, c.Monsoon)), after.Cells.Select(c => (c.Region, c.Surface, c.Monsoon)));
        Assert.Equal(before.ClimateZones!.Select(z => (z.Key, z.Value.Color)), after.ClimateZones!.Select(z => (z.Key, z.Value.Color)));
        Assert.Equal(before.Layers.Skip(1).Cast<TimedForce>().Select(l => (l.Id, l.Force, l.SwingDays, l.CellIds!.Value.Length)),
            after.Layers.Cast<TimedForce>().Select(l => (l.Id, l.Force, l.SwingDays, l.CellIds!.Value.Length)));
    }

    [Fact]
    public void MistakesAndLocksAreRefusedAndChangesCanBeUndone()
    {
        var world = World();
        var tundra = world.Scenarios[0].Environment!.ClimateZones!["Tundra"];
        void Refused(string why, Func<WorldProject> edit) => Assert.Contains(why, Assert.Throws<InvalidDataException>(edit).Message);
        Refused("color", () => world.SetZone(0, "Tundra", "Tundra", tundra with { Color = "blue" }));
        Refused("temperature, rain or both", () => world.SetZone(0, null, "Empty", new()));
        Refused("already is", () => world.SetZone(0, "Tundra", "Oceanic", tundra));
        Refused("already is", () => world.SetZone(0, null, "Oceanic", tundra));
        Refused("the sea", () => world.SetZone(0, null, "Deep", tundra with { Surface = ThermalSurface.Ocean }).PaintZone(0, [5], "Deep"));
        Refused("Enter a name", () => world.SetWeatherLayer(0, null, " ", new(new(1))));
        Refused("must not be empty", () => world.SetWeatherLayer(0, null, "Nothing", new(new())));
        Refused("must have only one of", () => world.SetWeatherLayer(0, null, "Both", new(new(1), When: new(Months: Summer, SwingDays: 3))));
        Refused("simulated weather", () => WorldProject.CreatePlanetary("p").SetWeatherLayer(0, null, "Warm", new(new(1))));

        var edits = new WorldEdits(world);
        edits.Apply(world.SetWeatherLayer(0, null, "Warm", new(new(1))));
        Assert.Contains(new(LayerKind.Effect, "dry", "Warm"), edits.LastChange!.Authored);
        Assert.True(edits.Undo());
        Assert.Null(edits.Current.Scenarios[0].WeatherLayers);
        Assert.True(edits.Redo());
        edits.SetDisplay(new(new(LayerKind.Effect, "dry", "Warm"), Locked: true));
        Refused("locked", () => edits.Current.RemoveWeatherLayer(0, "Warm"));
        edits.SetDisplay(new(new(LayerKind.Climate, "dry"), Locked: true));
        Refused("locked", () => edits.Current.RemoveZone(0, "Tundra"));
        Assert.Throws<InvalidDataException>(() => edits.Undo());
    }
}
