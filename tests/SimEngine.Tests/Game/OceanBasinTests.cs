using System.Collections.Immutable;
using SimEngine.Game.Ui.Console;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;
using static SimEngine.Game.Ui.Console.OceanBasin;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class OceanBasinTests
{
    [Fact]
    public void ClosedCornerAtTheSeamConservesHeatAndLeavesLandUntouched()
    {
        var world = Divide.Create();
        var body = new EnvironmentMap(ClimateGrid.Resolve(world, world.Scenarios[0])!).Bodies.Single();
        int n = body.Columns;
        int[] wet = [0, n - 1, n, 2 * n - 1];
        var cells = body.Cells.Select((cell, i) => cell with
        {
            Physical = wet.Contains(i) ? new(0, "ocean") : new(1000000, "land"),
        }).ToImmutableArray();
        var ocean = new OceanTransport(body with { Cells = cells });
        var air = new AirReading[cells.Length];
        var stores = new HeatStores[cells.Length];
        stores[0] = new(0, 1e9, 0, 0, 0);
        Assert.Equal(0, ocean.Advance(air, stores).PeakSpeedMs);
        Assert.Equal(1e9, stores[0].Water);
        air[0] = new(120, 0, 10000, 0);
        var day = ocean.Advance(air, stores);
        Assert.True(day.PeakSpeedMs > 0);
        Assert.True(stores[0].Water < 1e9);
        Assert.InRange(Math.Abs(day.HeatResidualJm2), 0, 1e-6);
        Assert.InRange(day.MaxVolumeResidualM, 0, 1e-12);
        Assert.Equal(0, stores[1].Water);
        double total = wet.Sum(i => stores[i].Water * cells[i].AreaM2);
        Assert.InRange(Math.Abs(total / (1e9 * cells[0].AreaM2) - 1), 0, 1e-12);
        var tiny = new OceanTransport(body with { Cells = cells.SetItem(0, cells[0] with { AreaM2 = 1 }) });
        var before = stores.ToArray();
        Assert.Throws<OceanLimitException>(() => tiny.Advance(air, stores));
        Assert.Equal(before, stores);
    }

    [Fact]
    public void CoupledDivideChangesWeatherAndReplaysOnlyWithTheSameSolver()
    {
        var world = Divide.Create();
        var profile = ClimateGrid.Resolve(world, world.Scenarios[0])!;
        var start = new DateOnly(2023, 12, 31);
        var map = EnvironmentMap.ForOceanExperiment(profile);
        var control = new EnvironmentModel(new(profile), start, 42);
        var currents = new EnvironmentModel(map, start, 42);
        Assert.Equal(control.WeatherCells.Select(control.Weather), currents.WeatherCells.Select(currents.Weather));
        Assert.Equal(control.WeatherCells.Select(control.Heat), currents.WeatherCells.Select(currents.Heat));
        var resumed = WorldEditorTests.Reload(map, start, 31);
        currents.AdvanceTo(start.AddDays(31));
        Assert.Equal(currents.Ocean, resumed.Ocean);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(control.Map, start, 42, EnvironmentSnapshot.Capture(currents)));
        foreach (var model in new[] { control, currents, resumed }) model.AdvanceTo(start.AddDays(213));
        Assert.Null(control.Ocean);
        Assert.True(currents.Ocean!.Value.PeakSpeedMs > 0);
        Assert.Contains(map.WeatherCells, id => control.Weather(id) != currents.Weather(id));
        Assert.Contains(map.WeatherCells, id => control.Heat(id)!.Value.WaterC10 != currents.Heat(id)!.Value.WaterC10);
        foreach (var id in map.WeatherCells)
        {
            Assert.Equal(currents.Heat(id), resumed.Heat(id));
            Assert.Equal(currents.Weather(id), resumed.Weather(id));
            if (currents.Heat(id)!.Value.Budget is { } budget)
                Assert.InRange(Math.Abs(budget.ResidualJm2), 0, 1e-4);
        }
    }

    [Fact]
    public void StillWaterDoesNotDriftOrDiffuseHeat()
    {
        var ocean = new OceanBasin((_, _) => false);
        for (int day = 0; day < 30; day++) ocean.Advance(0);
        foreach (int i in ocean.Water)
        {
            Assert.Equal(0, ocean.East(i));
            Assert.Equal(0, ocean.North(i));
            Assert.Equal(0, ocean.HeightM(i));
            Assert.Equal(InitialC(i), ocean.Temperature(i));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DividedBasinsRetainTheirOwnWaterAndHeat(bool slow)
    {
        var ocean = new OceanBasin((_, y) => y == 8, slow: slow);
        var south = ocean.Water.Where(i => i / Width < 8).ToArray();
        double SouthHeat() => south.Sum(i => ocean.Temperature(i) * (Depth + ocean.HeightM(i)));
        double total = ocean.HeatJ, local = SouthHeat();
        for (int day = 0; day < 365; day++) ocean.Advance(1);
        Assert.InRange(Math.Abs(ocean.HeatJ / total - 1), 0, 1e-12);
        Assert.InRange(Math.Abs(SouthHeat() / local - 1), 0, 1e-12);
        Assert.InRange(Math.Abs(south.Sum(ocean.HeightM)), 0, 1e-9);
        Assert.All(south.Where(i => i / Width == 7), i => Assert.Equal(0, ocean.North(i)));
        foreach (int i in ocean.Water)
        {
            Assert.InRange(Math.Abs(ocean.East(i)), 0, 2);
            Assert.InRange(Math.Abs(ocean.North(i)), 0, 2);
            Assert.InRange(ocean.Temperature(i), 12 - 1e-9, 27 + 1e-9);
        }
    }

    [Fact]
    public void FixedStressDrivesReturnFlowAndRotationMovesTheStrongBoundary()
    {
        foreach (bool reverse in new[] { false, true })
        {
            var ocean = new OceanBasin((_, _) => false, reverse);
            for (int day = 0; day < 180; day++) ocean.Advance(1);
            double Flow(int x) => ocean.Water.Where(i => i % Width == x).Average(ocean.North);
            Assert.True(Flow(1) > 0 && Flow(Width - 2) < 0);
            Assert.Equal(reverse, -Flow(Width - 2) > Flow(1));
            Assert.True(ocean.NorthJoules > 0);
        }
    }
}
