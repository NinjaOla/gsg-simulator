using SimEngine.Game.Packs;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class WeatherLayerTests : IDisposable
{
    private const string Layers = "bodies/earth/climate/regional/layers.json";
    private static readonly WorldAssetInfo Earth = WorldCatalog.Find("earth-old")!;
    private static readonly DateOnly Start = new(2024, 1, 1);
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("layers-");

    /// <summary>Earth with these layers instead of its own.</summary>
    private EnvironmentMap Only(string layers) => Mod(string.Concat(Earth.Content.WeatherLayers.Keys.Select(k => $"\"{k}\": null, ")) + layers).LoadEnvironment()!;

    private static uint At(EnvironmentMap map, double lat, double lon) => map.WeatherCells[map.WeatherCellIndex(lon, lat)];

    private static long Shift(EnvironmentModel model, uint cell) => model.Inspect(cell).Raw.MeanTemperatureMC;

    [Fact]
    public void ALayerWorksEverywhereOrInItsAreasWithASoftEdge()
    {
        var map = Only("""
            "Everywhere": { "force": { "temperatureC": -1 } },
            "Two places": { "areas": [[[40, 0], [40, 20], [55, 20], [55, 0]], [[-30, 20], [-30, 30], [-20, 30], [-20, 20]]], "fadeKm": 1000, "force": { "temperatureC": 5 } }
            """);
        var model = new EnvironmentModel(map, Start, 1);
        Assert.Equal(4_000, Shift(model, At(map, 48, 10)));
        Assert.Equal(4_000, Shift(model, At(map, -25, 25)));
        Assert.Equal(-1_000, Shift(model, At(map, 0, -60)));
        Assert.InRange(Shift(model, At(map, 48, 27)), 500, 3_500);
        // A force of its own does not change the dice, so the difference in the weather is the layer's.
        var plain = new EnvironmentModel(new(Earth.ReadEnvironment()! with { Layers = [], Bindings = [] }), Start, 1);
        Assert.Equal(plain.Weather(At(map, 48, 10)).TemperatureC10 + 40, model.Weather(At(map, 48, 10)).TemperatureC10);
    }

    [Fact]
    public void MonthsAndCyclesFollowTheCalendar()
    {
        var map = Only("""
            "Summer": { "when": { "months": [0, 0, 0, 0, 0, 1, 1, 0.5, 0, 0, 0, 0] }, "force": { "temperatureC": 2 } },
            "Ice age": { "when": { "cycleYears": 4, "curve": [0, -1, 0], "startYear": 0 }, "force": { "temperatureC": 8 } }
            """);
        var model = new EnvironmentModel(map, Start, 1);
        var cell = map.WeatherCells[0];
        Assert.Equal(0, Shift(model, cell));
        model.AdvanceTo(new(2024, 7, 1));
        Assert.InRange(Shift(model, cell), 2_000 - 8_000 * 183 / 730, 2_000 - 8_000 * 181 / 730);
        model.AdvanceTo(Start.AddDays(730));
        Assert.Equal(-8_000, Shift(model, cell));
        model.AdvanceTo(Start.AddDays(1460));
        Assert.Equal(0, Shift(model, cell));
    }

    [Fact]
    public void AMonsoonComesInSpellsAndKeepsTheAverage()
    {
        var own = Earth.LoadEnvironment()!;
        var map = Only("""
            "Spells": { "when": { "swingDays": 20 }, "force": { "rainChance": 1 } }
            """);
        var cells = own.WeatherCells.Where(id => own.Cell(id) is { LatitudeE6: > 5_000_000 and < 20_000_000, LongitudeE6: > 70_000_000 and < 125_000_000 }).ToArray();
        double Run(EnvironmentMap used, ulong seed, List<double> shares)
        {
            var model = new EnvironmentModel(used, Start, seed);
            long rain = 0;
            for (var day = 1; day <= 1461; day++)
            {
                model.AdvanceTo(Start.AddDays(day));
                rain += cells.Sum(c => (long)model.Weather(c).RainMm10);
                if (model.LastSettledDate.Month is >= 6 and <= 9) shares.Add(cells.Average(c => model.Weather(c).Wet ? 1.0 : 0));
            }
            return rain;
        }
        static double Spread(List<double> v) => Math.Sqrt(v.Average(x => Math.Pow(x - v.Average(), 2)));
        List<double> spells = [], steady = [];
        var plain = new EnvironmentMap(Earth.ReadEnvironment()! with { Layers = [], Bindings = [] });
        var (with, without) = (Run(map, 3, spells), Run(plain, 3, steady));
        Assert.True(Spread(spells) > 2 * Spread(steady), $"{Spread(spells)} against {Spread(steady)}");
        Assert.InRange(with / without, 0.9, 1.1);
    }

    [Fact]
    public void HurricanesComeInSeasonStayTogetherAndSurviveASave()
    {
        var map = Earth.LoadEnvironment()!;
        var model = new EnvironmentModel(map, new(2024, 7, 1), 5);
        EnvironmentSnapshot? saved = null;
        var hit = 0;
        // About one comes each year. Ten years without any would be a mistake.
        for (var day = 0; day < 3650 && hit < 4; day++)
        {
            model.AdvanceTo(model.LastSettledDate.AddDays(1));
            var exposed = map.WeatherCells.Count(id => model.Weather(id).HurricaneExposure);
            var storms = model.Storms.ToArray();
            Assert.Equal(storms.Length > 0, exposed > 0);
            if (storms.Length == 0) continue;
            var storm = Assert.Single(storms);
            Assert.Equal("Gulf hurricanes", storm.Layer);
            Assert.InRange(storm.Day, 1, 3);
            Assert.InRange(model.LastSettledDate.Month, 6, 11);
            Assert.InRange(exposed, 4, 15);
            Assert.All(map.WeatherCells.Where(id => model.Weather(id).HurricaneExposure), id => Assert.True(model.Weather(id).RainMm10 >= 250));
            hit++;
            saved ??= EnvironmentSnapshot.Capture(model);
        }
        Assert.True(hit > 0);
        var (a, b) = (new EnvironmentModel(map, new(2024, 7, 1), 5, saved), new EnvironmentModel(map, new(2024, 7, 1), 5, saved));
        Assert.Single(a.Storms);
        a.AdvanceTo(saved!.LastSettledDate.AddDays(60));
        b.AdvanceTo(saved.LastSettledDate.AddDays(30));
        var resumed = new EnvironmentModel(map, new(2024, 7, 1), 5, EnvironmentSnapshot.Capture(b));
        resumed.AdvanceTo(a.LastSettledDate);
        Assert.All(map.WeatherCells, id => Assert.Equal(a.Weather(id), resumed.Weather(id)));
    }

    [Fact]
    public void OtherLayersMakeStormsMoreLikely()
    {
        const string storms = """ "Storms": { "areas": [[[21, -98], [21, -84], [31, -84], [31, -98]]], "when": { "chancePerMonth": [0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1], "days": [1, 1], "radiusKm": 300 }, "force": { "stormRainMm": 20 } } """;
        int Count(string layers)
        {
            var model = new EnvironmentModel(Only(layers), Start, 9);
            return Enumerable.Range(1, 730).Count(day => { model.AdvanceTo(Start.AddDays(day)); return model.Storms.Any(); });
        }
        var usual = Count(storms);
        Assert.True(Count(storms + """, "Warm": { "areas": [[[15, -100], [15, -80], [35, -80], [35, -100]]], "force": { "stormChance": 9 } }""") > 3 * usual + 10);
        Assert.Equal(usual, Count(storms + """, "Elsewhere": { "areas": [[[-30, 100], [-30, 150], [0, 150], [0, 100]]], "force": { "stormChance": 9 } }"""));
    }

    [Fact]
    public void CarbonAndAshBecomeStocksAndDeposits()
    {
        var map = Only("""
            "Air": { "when": { "co2": { "normalTonnes": 1000000, "startTonnes": 2000000, "from": "industry" } }, "force": { "temperatureC": 3 } },
            "Ash": { "areas": [[[40, 0], [40, 20], [55, 20], [55, 0]]], "when": { "deposit": { "full": 1000, "fadePerDay": 0.02, "from": "war" } }, "force": { "temperatureC": -3, "rainAmount": -0.2 } }
            """);
        var model = new EnvironmentModel(map, Start, 1);
        Assert.Equal(3_000, Shift(model, map.WeatherCells[0]));
        Assert.Equal(2_000_000, model.Ledger("Air").ClosingTonnes);
        Assert.Equal(["industry", "industry", "war"], map.Bindings.Values.Select(b => b.ProducerId).Order());
    }

    [Fact]
    public void APackCanMoveOrStopTheWaterThatSinks()
    {
        Assert.Equal((17f, 13f), (Earth.SimulatedWeather!.Planet.Sinking!.Strength, Earth.SimulatedWeather.Planet.Sinking.Contrast));
        Assert.Null(Geography("""{ "sinkingSea": null }""").Planet.Sinking);
        var moved = Geography("""{ "sinkingSea": { "strength": 8, "sinks": [{ "south": 40, "north": 60, "west": 150, "east": 180 }] } }""").Planet.Sinking!;
        Assert.Equal((8f, 13f, 150f), (moved.Strength, moved.Contrast, moved.Sinks[0].West));
        Assert.Contains("sinkingSea", Assert.Throws<InvalidDataException>(() => Geography("""{ "sinkingSea": { "strength": 0 } }""").Planet).Message, StringComparison.Ordinal);

        SimulatedWeatherFiles Geography(string json)
        {
            var file = Path.Combine(_root.FullName, "mod", "bodies/earth/climate/simulated/geography.json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, json);
            return Mod("").SimulatedWeather!;
        }
    }

    [Theory]
    [InlineData(""" "A": { "force": {} } """, "A.force must not be empty")]
    [InlineData(""" "A": { "force": { "temperatureC": 99 } } """, "A.force.temperatureC must be")]
    [InlineData(""" "A": { "force": { "heat": 9 } } """, "heat")]
    [InlineData(""" "A": { "areas": [[[1, 2], [3, 4]]], "force": { "temperatureC": 1 } } """, "A.areas must be outlines")]
    [InlineData(""" "A": { "areas": [[[1, 2], [1, 2.1], [1.1, 2]]], "force": { "temperatureC": 1 } } """, "hold no cell")]
    [InlineData(""" "A": { "when": { "swingDays": 5, "months": [1,1,1,1,1,1,1,1,1,1,1,1] }, "force": { "temperatureC": 1 } } """, "only one of")]
    [InlineData(""" "A": { "when": { "cycleYears": 5, "curve": [0, 1, 0.5] }, "force": { "temperatureC": 1 } } """, "last like the first")]
    [InlineData(""" "A": { "when": { "chancePerMonth": [1,1,1,1,1,1,1,1,1,1,1,1], "days": [3, 1], "radiusKm": 300 }, "force": { "stormRainMm": 1 } } """, "A.when.days")]
    public void MistakesNameTheFileTheLayerAndTheField(string layer, string expected)
    {
        var error = Assert.Throws<InvalidDataException>(() => Mod(layer).LoadEnvironment());
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AModAddsChangesAndRemovesLayers()
    {
        var mod = Mod("""
            "Typhoons": { "areas": [[[8, 120], [8, 150], [30, 150], [30, 120]]], "when": { "chancePerMonth": [0,0,0,0,0,0,1,1,1,0,0,0], "days": [2, 5], "radiusKm": 500 }, "force": { "stormRainMm": 60 } },
            "Asian monsoon": { "force": { "rainChance": 0.5 } },
            "Gulf hurricanes": null
            """);
        var layers = mod.Content.WeatherLayers;
        Assert.Contains("Typhoons", layers.Keys);
        Assert.DoesNotContain("Gulf hurricanes", layers.Keys);
        Assert.Equal((0.5m, 5), (layers["Asian monsoon"].Force.RainChance, layers["Asian monsoon"].When!.SwingDays));
        Assert.NotEqual(Earth.Parts["climate"], mod.Parts["climate"]);
        var summary = PackChanges.Between(Earth, mod);
        Assert.Contains("1 weather layer added", summary);
        Assert.Contains("1 weather layer changed", summary);
        Assert.Contains("1 weather layer removed", summary);
    }

    private WorldAssetInfo Mod(string layers)
    {
        var mod = Path.Combine(_root.FullName, "mod");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(mod, Layers))!);
        File.WriteAllText(Path.Combine(mod, "pack.json"), """{"id":"mod","version":"1.0","targets":["earth-old"]}""");
        File.WriteAllText(Path.Combine(mod, Layers), $"{{ {layers} }}");
        var library = PackLibrary.Scan(Path.Combine(AppContext.BaseDirectory, "Worlds"), mod);
        return new WorldAssetInfo(library.Packs["earth-old"], library.Resolve("earth-old", "mod"));
    }

    public void Dispose() => _root.Delete(true);
}
