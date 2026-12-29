using System.Text.Json;
using SimEngine.Game.Packs;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class ClimateZoneTests : IDisposable
{
    private const string Body = "bodies/earth/", Zones = Body + "climate/regional/climateZones.json";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("zones-");
    private static readonly WorldAssetInfo Earth = WorldCatalog.Find("earth-old")!;

    [Fact]
    public void EveryCellOfEarthIsInAZoneAndKeepsItsOwnAverages()
    {
        var earth = Earth.ReadEnvironment()!;
        var zones = earth.ClimateZones!;
        Assert.All(earth.Cells, c => Assert.True(zones[c.Region].IsWhole && zones[c.Region].Color != null && zones[c.Region].Fits(c)));
        Assert.All(earth.Cells, c => Assert.Equal($"{c.CellId}", c.Normal));
        var normals = earth.Normals.ToDictionary(n => n.Id, n => n.Months);
        double Year(ClimateCell c) => normals[c.Normal!].Average(m => m.TemperatureC10) / 10;
        Assert.All(earth.Cells.Where(c => c.Region == "Hot desert"), c => Assert.True(Year(c) >= 18));
        Assert.All(earth.Cells.Where(c => c.Region == "Cold desert"), c => Assert.True(Year(c) < 18));
    }

    [Fact]
    public void WithoutAveragesTheZonesDecide()
    {
        Write(Body + "body.json", """{"climate":"climate/cells.json"}""");
        Write(Body + "climate/cells.json", File.ReadAllText(Earth.EnvironmentPath!));
        var map = Mod().LoadEnvironment()!;
        var zones = map.ClimateZones!;
        var dry = map.Cells.Values.First(c => c is { Region: "Hot desert", LatitudeE6: > 0 });
        var south = map.Cells.Values.First(c => c is { Region: "Hot desert", LatitudeE6: < 0 });
        Assert.Equal(zones["Hot desert"].RainMm!, map.Region(dry.CellId).Months.Select(m => m.PrecipitationMm10 / 10m));
        Assert.Equal(map.Region(dry.CellId).Months[0], map.Region(south.CellId).Months[6]);

        // The weather follows: deserts are dry, and hot or cold.
        var start = new DateOnly(2024, 1, 1);
        var weather = new EnvironmentModel(map, start, 5);
        var cells = map.Bodies[0].Cells;
        var rain = new Dictionary<string, (double Rain, double Heat, int Count)>();
        for (var day = 1; day <= 60; day++)
        {
            weather.AdvanceTo(start.AddDays(day));
            foreach (var cell in cells.Where(c => c.LatitudeE6 > 0 && c.Region is "Hot desert" or "Cold desert" or "Tropical rainforest"))
            {
                var today = weather.Weather(cell.CellId);
                var sum = rain.GetValueOrDefault(cell.Region);
                rain[cell.Region] = (sum.Rain + today.RainMm10 + today.SnowfallMm10, sum.Heat + today.TemperatureC10, sum.Count + 1);
            }
        }
        double Rain(string zone) => rain[zone].Rain / rain[zone].Count;
        double Heat(string zone) => rain[zone].Heat / rain[zone].Count / 10;
        Assert.True(Rain("Tropical rainforest") > 10 * Rain("Hot desert"));
        Assert.True(Heat("Hot desert") > Heat("Cold desert") + 10);
    }

    [Fact]
    public void ZonesCanBePlacedAndCombined()
    {
        // Southern Norway and Sweden dry, and the part east of 12 E hot as well. Patagonia becomes a cold desert.
        Write(Zones, """
            {
              "Dry": { "rainMm": [2,2,2,2,2,2,2,2,2,2,2,2], "areas": [[[58,6],[58,18],[63,18],[63,6]]] },
              "Hot": { "temperatureC": [30,30,30,30,30,30,30,30,30,30,30,30], "areas": [[[58,12],[58,18],[63,18],[63,12]]] },
              "Cold desert": { "areas": [[[-50,-72],[-50,-66],[-40,-66],[-40,-72]]] }
            }
            """);
        var mod = Mod();
        var (before, after) = (Earth.LoadEnvironment()!, mod.LoadEnvironment()!);
        Assert.Contains("2 climate zones added", PackChanges.Between(Earth, mod));
        Assert.Contains("1 climate zone changed", PackChanges.Between(Earth, mod));

        var oslo = Cell(after, 60, 9);
        Assert.Equal("Cold desert", oslo.Region);
        Assert.All(after.Region(oslo.CellId).Months, m => Assert.Equal(20, m.PrecipitationMm10));
        Assert.Equal(before.Region(oslo.CellId).Months.Select(m => m.TemperatureC10), after.Region(oslo.CellId).Months.Select(m => m.TemperatureC10));
        var sweden = Cell(after, 60, 15);
        Assert.Equal(("Hot desert", ThermalSurface.Desert), (sweden.Region, sweden.Surface));
        Assert.All(after.Region(sweden.CellId).Months, m => Assert.Equal(new MonthlyNormal(300, 20), m));
        var patagonia = Cell(after, -45, -69);
        Assert.Equal("Cold desert", patagonia.Region);
        Assert.True(after.Region(patagonia.CellId).Months[0].TemperatureC10 > after.Region(patagonia.CellId).Months[6].TemperatureC10 + 200);

        // The sea and everything outside stay as they were.
        var changed = after.Cells.Values.Where(c => Climate(c) != Climate(before.Cell(c.CellId))).ToArray();
        Assert.NotEmpty(changed);
        Assert.All(changed, c => Assert.True(c.Surface != ThermalSurface.Ocean && (c.LatitudeE6 is > 58_000_000 and < 63_000_000 || c.LatitudeE6 is < -40_000_000 and > -50_000_000)));

        static (string, string?, ThermalSurface, bool) Climate(ClimateCell c) => (c.Region, c.Normal, c.Surface, c.Monsoon);
    }

    [Fact]
    public void ACellIsNamedAfterItsNewAverages()
    {
        var sahara = Earth.ReadEnvironment()!.Cells.First(c => c.Region == "Hot desert" && c.LatitudeE6 is > 20_000_000 and < 25_000_000);
        Normals(27, 240);
        Assert.Equal("Tropical rainforest", Mod().LoadEnvironment()!.Cell(sahara.CellId).Region);
        Normals(27, 1);
        Assert.Equal("Hot desert", Mod().LoadEnvironment()!.Cell(sahara.CellId).Region);

        void Normals(int celsius, int mm) => Write(Body + "climate/regional/normals.json",
            JsonSerializer.Serialize(new Dictionary<string, int[][]> { [$"{sahara.CellId}"] = [.. Enumerable.Repeat(new[] { celsius, mm }, 12)] }));
    }

    [Theory]
    [InlineData("""{"Hot desert":{"rainMm":[1,2]}}""", "12 values")]
    [InlineData("""{"Hot desert":{"color":"red"}}""", "#E39550")]
    [InlineData("""{"Hot desert":{"areas":[[[0,-30],[0,-20],[5,-20]]]}}""", "hold no cell")] // in the Atlantic
    [InlineData("""{"Odd":{"areas":[[[20,0],[20,10],[25,10]]]}}""", "temperatureC, rainMm or both")]
    public void MistakesAreExplained(string zones, string message)
    {
        Write(Zones, zones);
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => Mod().ReadEnvironment()).Message);
    }

    private static ClimateCell Cell(EnvironmentMap map, double latitude, double longitude) =>
        map.Cell(map.WeatherCells[map.WeatherCellIndex(longitude, latitude)]);

    private WorldAssetInfo Mod()
    {
        Write("pack.json", """{"id":"mod","version":"1.0","targets":["earth-old"]}""");
        var library = PackLibrary.Scan(Path.Combine(AppContext.BaseDirectory, "Worlds"), Path.Combine(_root.FullName, "mod"));
        return new WorldAssetInfo(library.Packs["earth-old"], library.Resolve("earth-old", "mod"));
    }

    private void Write(string name, string text)
    {
        var path = Path.Combine(_root.FullName, "mod", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose() => _root.Delete(true);
}
