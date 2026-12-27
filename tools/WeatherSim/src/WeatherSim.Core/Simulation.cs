using WeatherSim.Compute;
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

    // Only for layers in ordinary code, when the rest runs on the graphics card. Leaving these out is safe but slow: the whole world is then
    // copied off the card and back every time the layer runs. A layer made of cell jobs (Compute.ICellLayer) runs on the card and needs none of it.

    /// <summary>True if Update would do nothing now.</summary>
    bool Idle(World world) => false;
    /// <summary>The arrays Update reads, or null for all.</summary>
    IEnumerable<float[]>? Reads(World world) => null;
    /// <summary>The arrays Update has changed, or null for all. Asked after it ran.</summary>
    IEnumerable<float[]>? Writes(World world) => null;
}

public sealed class SimClock(DateTime start, int yearDays)
{
    public DateTime Now { get; internal set; } = start;
    public long Hour => (long)(Now - DateTime.UnixEpoch).TotalHours;
    /// <summary><see cref="YearPart.Season"/>: 0 to 366 on every planet.</summary>
    public double DayOfYear => YearPart.Season(Now, yearDays);
    public bool Due(Cadence c) => Hour % (int)c == 0;
}

/// <summary>The numbers blew up. Restart from a saved state; the weather will take a different path.</summary>
public sealed class WeatherUnstableException(DateTime when) : Exception($"The simulated weather became unstable at {when:yyyy-MM-dd HH:mm}.");

public sealed class Simulation : IDisposable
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
    public void Tick() => Run(1);
    public void RunDays(double days) => Run((int)Math.Ceiling(days * 24));

    /// <summary>
    /// Advances the world by many hours. On a graphics card this is much faster than the same number of ticks, because the world is copied to the
    /// card and back only once. <see cref="World"/> is up to date when it returns.
    /// </summary>
    public void Run(int hours)
    {
        if (hours <= 0) return;
        if (Card() is not { } card) { for (int h = 0; h < hours; h++) Hour(); return; }
        try
        {
            lock (card.Turn)
            {
                card.Enter();
                for (int h = 0; h < hours; h++) Hour(card);
                card.Leave();
            }
        }
        catch (Exception e)
        {
            // What is in World now may be half old and half new, so there is no way to carry on from here.
            Drop();
            if (e is WeatherUnstableException) throw;
            _refused = (World.Options.UseGpu, World.Options.GpuName); GpuNote = "The graphics card stopped working: " + e.Message;
            throw new GpuFailedException(e);
        }
    }

    void Hour()
    {
        foreach (var layer in _layers) if (Due(layer)) layer.Update(World);
        World.Clock.Now = World.Clock.Now.AddHours(1);
    }

    void Hour(OnGpu card)
    {
        foreach (var layer in _layers)
        {
            if (!Due(layer)) continue;
            if (layer is ICellLayer cells) { cells.Run(card); continue; }
            if (layer.Idle(World)) continue;
            if (layer.Reads(World) is { } reads) card.Reading([.. reads]); else card.Leave(true);
            layer.Update(World);
            if (layer.Writes(World) is { } writes) { card.Changed([.. writes]); card.SendGround(); } else card.Enter();
        }
        World.Clock.Now = World.Clock.Now.AddHours(1);
    }

    bool Due(ILayer layer) => World.Options.EverythingHourly || World.Clock.Due(layer.Every);

    // --- graphics card ---

    [NotCopied] OnGpu? _card;
    [NotCopied] (bool, string) _using, _refused;

    /// <summary>True while the climate is calculated on a graphics card.</summary>
    public bool OnGpu => _card != null;
    /// <summary>The card in use, or why there is none. Empty as long as nobody asked for one.</summary>
    public string GpuNote { get; private set; } = "";

    /// <summary>Turns the card on or off now, as the options say, instead of at the next run. Checking a card takes a few seconds the first time.</summary>
    public void ChooseDevice() => Card();

    OnGpu? Card()
    {
        var want = (World.Options.UseGpu, World.Options.GpuName);
        if (want == _using) return _card;
        if (want == _refused) return null;
        if (_card != null) { lock (_card.Turn) _card.Leave(true); Drop(); }
        _using = want; GpuNote = "";
        if (!want.UseGpu) return null;
        if (Gpu.Open(want.GpuName, out string note) is not { } device) { GpuNote = note + " Calculating on the CPU."; return null; }
        if (GpuCheck.Problem(this, device) is { } problem) { GpuNote = $"{note} is not used: {problem} Calculating on the CPU."; return null; }
        GpuNote = note;
        return _card = new OnGpu(World, device);
    }

    /// <summary>Puts this simulation on a card without checking it first. For the check itself.</summary>
    internal void Use(ILGPU.Runtime.Accelerator device) { _using = (World.Options.UseGpu, World.Options.GpuName); _card = new OnGpu(World, device); }
    internal void LeaveCard() => Drop();
    /// <summary>Gives back the graphics card's memory. Not needed for a simulation that never used one.</summary>
    public void Dispose() => Drop();
    void Drop() { try { _card?.Dispose(); } catch { /* a card that has failed cannot free its memory either */ } _card = null; _using = default; }

    // --- saved games ---

    /// <summary>Writes the world to the last digit: after <see cref="Load"/> it goes on exactly as this one does. About 10 MB.</summary>
    public void Save(Stream stream) { if (_card != null) lock (_card.Turn) _card.Leave(true); ExactState.Save(World, stream); }
    /// <summary>Replaces the world by one from <see cref="Save"/>. This simulation must have the same options and grid.</summary>
    public void Load(Stream stream) { Drop(); ExactState.Load(World, stream); }

    // --- copies ---

    /// <summary>
    /// An exact copy that goes its own way from here. Run both and they stay identical to the last digit, as long as nobody interferes and both
    /// are calculated on the same kind of device. <see cref="Forecast"/> uses it to look ahead.
    /// </summary>
    public Simulation Copy()
    {
        if (_card != null) lock (_card.Turn) _card.Leave(true);
        return DeepCopy.Of(this);
    }
}

/// <summary>The graphics card gave an error in the middle of a run. The world cannot be used any more: start again from a saved world or a copy.</summary>
public sealed class GpuFailedException(Exception why) : Exception("The graphics card stopped working: " + why.Message, why);
