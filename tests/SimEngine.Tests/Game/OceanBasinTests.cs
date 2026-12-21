using SimEngine.Game.Ui.Console;
using static SimEngine.Game.Ui.Console.OceanBasin;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class OceanBasinTests
{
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
