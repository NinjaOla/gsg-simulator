using System.Diagnostics;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Web;

/// <summary>Any field left out keeps its current value.</summary>
public record WhatIf(bool? Rotation, bool? Seasons, bool? Currents, bool? LeaveCoast, bool? Sinking, string? Range, bool? Standing, bool? Hurricanes, bool? Quakes, float? QuakeRate);

/// <summary>Runs the simulation on its own thread. Requests read it between ticks, under one lock.</summary>
public sealed class SimHost : BackgroundService
{
    readonly object _gate = new();
    readonly string? _state;
    readonly bool _hourly, _hurricanes, _quakes; readonly float _quakeRate = 1;
    readonly ManualResetEventSlim _wake = new(true);
    Simulation _sim;
    volatile bool _playing;
    volatile float _hoursPerSecond = 6;
    int _steps;

    public SimHost(IConfiguration config)
    {
        string file = config["state"] ?? Path.Combine(AppContext.BaseDirectory, "data", StateName);
        _hourly = config["hourly"] == "true"; _hurricanes = config["hurricanes"] == "true"; _quakes = config["quakes"] == "true";
        if (float.TryParse(config["quakeRate"], System.Globalization.CultureInfo.InvariantCulture, out float rate)) _quakeRate = Rate(rate);
        _state = config["cold"] == "true" ? null : File.Exists(file) ? file : null;
        if (_state == null && config["cold"] != "true") Console.WriteLine($"No saved world at {file}, so this starts from still air. The {NX} x {NY} grid needs its own; the README shows how to make one.");
        _sim = Create();
        _playing = config["paused"] != "true";
    }

    Simulation Create()
    {
        var sim = new Simulation(new SimOptions { EverythingHourly = _hourly, Hurricanes = _hurricanes, Quakes = _quakes, QuakeRate = _quakeRate });
        if (_state != null) sim.World.Load(_state);
        sim.Tick();
        return sim;
    }

    public T Read<T>(Func<World, T> read) { lock (_gate) return read(_sim.World); }

    public void Run(bool playing, float hoursPerSecond, int step)
    {
        _playing = playing; _hoursPerSecond = Math.Clamp(hoursPerSecond, 0.5f, 100000);
        if (step > 0) Interlocked.Add(ref _steps, Math.Min(step, 24));
        _wake.Set();
    }

    public void Restart() { var fresh = Create(); lock (_gate) _sim = fresh; }

    public void Apply(WhatIf q)
    {
        lock (_gate)
        {
            var w = _sim.World;
            w.Options = w.Options with
            {
                Rotation = q.Rotation ?? w.Options.Rotation,
                AxialTilt = q.Seasons is { } s ? (s ? 23.44f : 0) : w.Options.AxialTilt,
                Hurricanes = q.Hurricanes ?? w.Options.Hurricanes, Quakes = q.Quakes ?? w.Options.Quakes, QuakeRate = Rate(q.QuakeRate ?? w.Options.QuakeRate),
                OceanCurrents = q.Currents ?? w.Options.OceanCurrents,
                AtlanticSinking = q.Sinking ?? w.Options.AtlanticSinking, CurrentsLeaveCoast = q.LeaveCoast ?? w.Options.CurrentsLeaveCoast,
            };
            if (q.Range != null && w.Terrain.Ranges.Find(r => r.Name == q.Range) is { } range) range.Enabled = q.Standing ?? true;
        }
    }

    static float Rate(float r) => float.IsFinite(r) ? Math.Clamp(r, 0, 1000) : 1;

    public string Command(string text) => Read(w => Commands.Run(w, text));

    public object Describe() => Read(w => new
    {
        nx = NX, ny = NY, sub = Sub, tiles = w.Terrain.TileCount,
        spunUp = _state != null,
        layers = _sim.Layers.Select(l => new { name = l.Name, every = (w.Options.EverythingHourly ? Cadence.Hourly : l.Every).ToString() }),
        ranges = w.Terrain.Ranges.Select(r => new { r.Name, r.Enabled, cells = r.CellCount }),
        rotation = w.Options.Rotation, seasons = w.Options.AxialTilt > 0, currents = w.Options.OceanCurrents, sinking = w.Options.AtlanticSinking, leaveCoast = w.Options.CurrentsLeaveCoast,
        hourly = w.Options.EverythingHourly, hurricanes = w.Options.Hurricanes, quakes = w.Options.Quakes, quakeRate = w.Options.QuakeRate,
        basins = Layers.HurricaneBasin.Earth.Select(b => new { b.Name, b.South, b.North, b.West, b.East }),
        playing = _playing, hoursPerSecond = _hoursPerSecond,
    });

    /// <summary>768 x 376 bytes: 1 where a subcell is land.</summary>
    public byte[] Ground() => Read(w =>
    {
        var b = new byte[NX * Sub * NY * Sub];
        for (int y = 0, n = 0; y < NY * Sub; y++) for (int x = 0; x < NX * Sub; x++) b[n++] = (byte)(w.Terrain.TileIsLand[w.Terrain.TileAt(x, y)] ? 1 : 0);
        return b;
    });

    protected override Task ExecuteAsync(CancellationToken stop) => Task.Factory.StartNew(() =>
    {
        var clock = Stopwatch.StartNew(); double due = 0; 
        while (!stop.IsCancellationRequested)
        {
            bool step = false;
            if (!_playing)
            {
                if (Volatile.Read(ref _steps) > 0) { Interlocked.Decrement(ref _steps); step = true; }
                else { _wake.Reset(); if (!_playing && _steps == 0) _wake.Wait(200, stop); due = clock.Elapsed.TotalSeconds; continue; }
            }
            try { lock (_gate) _sim.Tick(); }
            catch (WeatherUnstableException e) { Console.WriteLine(e.Message + " Starting over from the saved world."); Restart(); }
            Thread.Yield();
            if (step) continue;
            due = Math.Max(due + 1.0 / _hoursPerSecond, clock.Elapsed.TotalSeconds - 0.25);
            double wait = due - clock.Elapsed.TotalSeconds;
            if (wait > 0.001) Thread.Sleep((int)(Math.Min(wait, 0.5) * 1000)); else Thread.Sleep(0);
        }
    }, stop, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}
