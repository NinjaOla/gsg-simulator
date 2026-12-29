using SimEngine.Game.Ui.Console.Game;
using SimEngine.Game.Ui.Console.Game.Commands;
using SimEngine.Game.Worlds;
using WeatherSim;
using WeatherSim.Layers;
using WeatherSim.Maps;
using Xunit;

namespace SimEngine.Tests.Game;

public class WeatherMapTests
{
    private static readonly Lazy<Simulation> World = new(() =>
    {
        var simulation = new Simulation(new SimOptions { Hurricanes = true, Quakes = true, Seed = 3 });
        simulation.World.Load(WorldCatalog.Find("earth-old")!.SimulatedWeather!.Start!);
        HurricaneLayer.Plant(simulation.World, 20, -60, 60, "Test");
        QuakeLayer.Strike(simulation.World, 38.3f, 142.4f, 9.1f);
        simulation.Run(2);
        return simulation;
    });

    private static MapFrame Frame(string layer) => MapFrame.Decode(Frames.Build(World.Value.World, layer));

    private static (string, float, float)? Find(string name) => name == "Bergen" ? ("Bergen", 60.4f, 5.3f) : null;

    [Fact]
    public void EveryLayerPaintsAnOpaquePicture_WithMoreThanOneColour()
    {
        var painter = new MapPainter(256, 128);
        foreach (var layer in MapLayer.All)
        {
            painter.Paint(Frame(layer.Id), new MapLook());
            Assert.All(painter.Pixels, p => Assert.Equal(255, p.A));
            Assert.True(painter.Pixels.Distinct().Count() > 5, layer.Id);
        }
    }

    [Fact]
    public void AGlobeTextureIsTheFlatMapTurnedHalfAround()
    {
        var frame = Frame("height");
        MapPainter flat = new(256, 128), globe = new(256, 128);
        var look = new MapLook { Coastline = false };
        flat.Paint(frame, look);
        globe.Paint(frame, look with { West = 0 });
        for (var y = 0; y < 128; y++)
            for (var x = 0; x < 256; x++)
            {
                MapColor a = flat.Pixels[y * 256 + x], b = globe.Pixels[y * 256 + (x + 128) % 256];
                Assert.True(Math.Abs(a.R - b.R) <= 2 && Math.Abs(a.G - b.G) <= 2 && Math.Abs(a.B - b.B) <= 2, $"{x}, {y}: {a} and {b}");
            }
    }

    [Fact]
    public void StormsAreMarked_OnlyOnMapsOfTheAir()
    {
        var painter = new MapPainter(256, 128);
        Assert.Contains(painter.Paint(Frame("wind"), new MapLook()), s => s.Kind == MapSignKind.Storm && MathF.Abs(s.Lon + 60) < 3);
        Assert.Empty(painter.Paint(Frame("sea"), new MapLook()));
    }

    [Fact]
    public void ThePolesAreNoCoastsForATsunami()
    {
        var frame = Frame("quake");
        Assert.NotEmpty(frame.Head.Coasts);
        Assert.DoesNotContain(frame.Head.Coasts, c => c[1] == frame.SY - 1);
    }

    [Theory]
    [InlineData(0, 0, 0.5f, 0.5f)]
    [InlineData(45, 90, 0.75f, 0.25f)]
    [InlineData(-90, -180, 0, 1)]
    public void PlacesAreFoundOnTheWorldMap(float lat, float lon, float x, float y)
    {
        var painter = new MapPainter(64, 32);
        painter.Paint(Frame("height"), new MapLook());
        painter.Locate(lat, lon, out var atX, out var atY);
        Assert.Equal(x, atX, 3);
        Assert.Equal(y, atY, 3);
    }

    [Theory]
    [InlineData("", "temperature", 1, false)]
    [InlineData("rain", "rain", 1, false)]
    [InlineData("wind x4 Bergen", "wind", 4, true)]
    [InlineData("Bergen", "temperature", 5, true)]
    [InlineData("press 60.4 5.3 x2", "pressure", 2, true)]
    public void MapCommandsAreUnderstood(string words, string layer, float zoom, bool place)
    {
        var view = WeatherMaps.Parse(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), Find, out var problem);
        Assert.NotNull(view);
        Assert.Equal("", problem);
        Assert.Equal((layer, zoom), (view.Layer.Id, view.Zoom));
        Assert.Equal(place ? (60.4f, 5.3f) : null, view.Place);
    }

    [Theory]
    [InlineData("rain x0")]
    [InlineData("rain x99")]
    [InlineData("rain xNaN")]
    [InlineData("rain Nowhere")]
    [InlineData("rain 91 0")]
    [InlineData("rain 0 NaN")]
    public void WrongMapCommandsAreExplained(string words)
    {
        Assert.Null(WeatherMaps.Parse(words.Split(' '), Find, out var problem));
        Assert.NotEmpty(problem);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTerminalMapFits_AndShowsThePlace(bool colors)
    {
        var frame = Frame("wind");
        foreach (var (zoom, lat, lon) in new[] { (1f, 0f, 0f), (6, 89, 179), (24, -90, -180) })
        {
            var view = new WeatherMaps.View(frame.Layer, zoom, (lat, lon), null);
            var lines = ConsoleCapture.Render(WeatherMaps.Draw(frame, view, 100, 20, colors), 100);
            Assert.InRange(lines.Length, 10, 20);
            Assert.Contains(lines, l => l.Contains('+', StringComparison.Ordinal));
        }
    }
}
