using WeatherSim.Layers;

namespace WeatherSim;

public enum Cadence { Hourly = 1, SixHourly = 6, Daily = 24 }

/// <summary>
/// One layer of the simulation. Layers run bottom to top; each says how often it needs to run.
/// To add your own (volcanic ash, cities, crops, ...), implement this and pass it to <see cref="Simulation.AddOnTop"/>.
/// </summary>
public interface ILayer
{
    string Name { get; }
    /// <summary>A daily layer runs hourly under <see cref="SimOptions.EverythingHourly"/>; scale anything "per day" by <see cref="World.SlowHours"/> / 24.</summary>
    Cadence Every { get; }
    void Update(World world);
}

public sealed class SimClock(DateTime start)
{
    public DateTime Now { get; internal set; } = start;
    public long Hour => (long)(Now - DateTime.UnixEpoch).TotalHours;
    public double DayOfYear => (Now - new DateTime(Now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
    public int Month => Now.Month - 1;
    public bool Due(Cadence c) => Hour % (int)c == 0;
}

/// <summary>The numbers blew up. Restart from a saved state; the weather will take a different path.</summary>
public sealed class WeatherUnstableException(DateTime when) : Exception($"The simulated weather became unstable at {when:yyyy-MM-dd HH:mm}.");

public sealed class Simulation
{
    public World World { get; }
    readonly List<ILayer> _layers;
    public IReadOnlyList<ILayer> Layers => _layers;

    public Simulation(SimOptions? options = null)
    {
        World = new World(options ?? new SimOptions());
        _layers =
        [
            // basic physics
            new SunLayer(), new RadiationLayer(), new SurfaceLayer(), new RainLayer(), new WindLayer(),
            // storms too small for the cells; does nothing unless switched on
            new HurricaneLayer(),
            // chance events from below: also nothing unless switched on or set off by hand
            new QuakeLayer(),
            // the ground
            new TerrainLayer(), new VegetationLayer(),
            // the sea
            new WarmSeaLayer(), new SeaIceLayer(), new OceanLayer(),
            // bookkeeping: monthly climate and monsoon detection
            new ClimateLayer(),
        ];
    }

    public Simulation AddOnTop(ILayer layer) { _layers.Add(layer); return this; }

    /// <summary>Advances the world by one hour.</summary>
    public void Tick()
    {
        foreach (var layer in _layers)
            if (World.Options.EverythingHourly || World.Clock.Due(layer.Every)) layer.Update(World);
        World.Clock.Now = World.Clock.Now.AddHours(1);
    }

    public void RunDays(double days) { for (int h = 0; h < days * 24; h++) Tick(); }
}
