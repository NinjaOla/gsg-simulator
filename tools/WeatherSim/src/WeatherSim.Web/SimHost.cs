using System.Diagnostics;
using WeatherSim.Compute;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Web;

/// <summary>Any field left out keeps its current value.</summary>
public record WhatIf(bool? Rotation, bool? Seasons, bool? Currents, bool? LeaveCoast, bool? Sinking, string? Range, bool? Standing, bool? Hurricanes, bool? Quakes, float? QuakeRate, bool? Gpu);

/// <summary>Runs the simulation on its own thread. Requests read it between ticks, under one lock.</summary>
public sealed class SimHost : BackgroundService
{
    readonly object _gate = new();
    readonly string? _state;
    readonly bool _hourly, _hurricanes, _quakes; readonly float _quakeRate = 1;
    bool _gpu; readonly string _gpuName;
    readonly ManualResetEventSlim _wake = new(true);
    Simulation _sim;
    volatile bool _playing;
    volatile float _hoursPerSecond = 6;
    int _steps;
    Forecast? _forecast; bool _outdated;

    public SimHost(IConfiguration config)
    {
        string file = config["state"] ?? Path.Combine(AppContext.BaseDirectory, "data", StateName);
        _hourly = config["hourly"] == "true"; _hurricanes = config["hurricanes"] == "true"; _quakes = config["quakes"] == "true";
        if (float.TryParse(config["quakeRate"], System.Globalization.CultureInfo.InvariantCulture, out float rate)) _quakeRate = Rate(rate);
        _gpuName = config["gpuName"] ?? ""; _gpu = config["gpu"] == "true" || _gpuName != "";
        _state = config["cold"] == "true" ? null : File.Exists(file) ? file : null;
        if (_state == null && config["cold"] != "true") Console.WriteLine($"No saved world at {file}, so this starts from still air. The {NX} x {NY} grid needs its own; the README shows how to make one.");
        if (_gpu) Console.WriteLine("Trying the graphics card. This takes a few seconds.");
        _sim = Create();
        Console.WriteLine(_gpu ? _sim.GpuNote + (_sim.OnGpu ? " calculates the climate." : "") : Gpu.Available ? $"{Gpu.Summary}. Not used; add --gpu true to calculate on it." : "Calculating on the CPU.");
        _playing = config["paused"] != "true";
    }

    Simulation Create()
    {
        var sim = new Simulation(new SimOptions { EverythingHourly = _hourly, Hurricanes = _hurricanes, Quakes = _quakes, QuakeRate = _quakeRate, UseGpu = _gpu, GpuName = _gpuName });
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

    public void Restart() { var fresh = Create(); lock (_gate) { _sim.Dispose(); _sim = fresh; _outdated = true; } }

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
                UseGpu = q.Gpu ?? w.Options.UseGpu,
            };
            if (q.Gpu is { } gpu) { _gpu = gpu; _sim.ChooseDevice(); }
            _outdated = true;
            if (q.Range != null && w.Terrain.Ranges.Find(r => r.Name == q.Range) is { } range) range.Enabled = q.Standing ?? true;
        }
    }

    static float Rate(float r) => float.IsFinite(r) ? Math.Clamp(r, 0, 1000) : 1;

    /// <summary>A typed command. The ones about the whole simulation are handled here, those about the world in <see cref="Commands"/>.</summary>
    public string Command(string text)
    {
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words.FirstOrDefault())
        {
            case "gpu":
                if (words.Length > 1 && words[1] is "on" or "off") Apply(new WhatIf(null, null, null, null, null, null, null, null, null, null, words[1] == "on"));
                return Read(_ => _sim.OnGpu ? $"Calculating on: {_sim.GpuNote}." : !Gpu.Available ? $"{Gpu.Summary} Calculating on the CPU."
                    : $"{Gpu.Summary}. {(_sim.GpuNote != "" ? _sim.GpuNote : "Calculating on the CPU. Type gpu on to use it.")}");
            case "forecast":
                if (words.Length > 1) return int.TryParse(words[1], out int months) && months is >= 1 and <= 24 ? LookAhead(months) : "Use: forecast MONTHS, 1 to 24.";
                return Read(_ => ForecastText());
            case "quake" or "earthquake" or "volcano" or "erupt" or "eruption": lock (_gate) { _outdated = true; return Commands.Run(_sim.World, text); }
            default: return Read(w => Commands.Run(w, text));
        }
    }

    // --- looking ahead ---

    public string LookAhead(int months)
    {
        lock (_gate)
        {
            var now = _sim.World.Clock.Now; int days = (int)(now.AddMonths(Math.Clamp(months, 1, 24)) - now).TotalDays;
            if ((long)days * Cells * 18 > 4_000_000_000) return "That is too much to remember on this grid. Ask for fewer months.";
            _forecast?.Stop();
            _forecast = Forecast.Start(_sim, days); _outdated = false;
            return $"Looking {days} days ahead, from {_forecast.From:d MMMM yyyy}. The simulation goes on meanwhile. Type forecast to see how far it is.";
        }
    }

    string ForecastText()
    {
        if (_forecast is not { } f) return "No forecast yet. Type forecast 3 for the next three months.";
        if (f.Work.IsFaulted) return "The forecast stopped: " + f.Work.Exception!.GetBaseException().Message;
        string text = $"{f.Done} of {f.Days} days, until {f.From.AddDays(f.Done):d MMMM yyyy}, on the {(f.OnGpu ? "graphics card" : "CPU")}." + (_outdated ? " Out of date: something was changed since it was made." : "");
        if (!f.Work.IsCompleted) return text;
        return text + $" Coming: {f.Hurricanes.Count} hurricanes and tropical storms, {f.Quakes.Count} quakes at sea, {f.Eruptions.Count} eruptions.";
    }

    /// <summary>The forecast for one place, by month.</summary>
    public object Outlooks(float? lat, float? lon)
    {
        Forecast? f; string text; bool outdated;
        lock (_gate) { f = _forecast; text = ForecastText(); outdated = _outdated; }
        if (f == null) return new { text, running = false, done = 0, days = 0 };
        int cell = lat is { } a && lon is { } b ? CellAt(Math.Clamp(a, -89.9f, 89.9f), b) : -1;
        return new
        {
            text, outdated, running = !f.Work.IsCompleted, done = f.Done, days = f.Days,
            months = cell < 0 ? [] : f.Months().Select(m => new
            {
                name = m.Month.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), days = m.To - m.From,
                air = f.Mean(Outlook.Air, m.From, m.To, cell), rain = f.Mean(Outlook.Rain, m.From, m.To, cell) * (m.To - m.From),
                coldest = Enumerable.Range(m.From, m.To - m.From).Min(d => f[Outlook.Coldest, d, cell]), warmest = Enumerable.Range(m.From, m.To - m.From).Max(d => f[Outlook.Warmest, d, cell]),
                storm = Enumerable.Range(m.From, m.To - m.From).Max(d => f[Outlook.Storm, d, cell]),
            }).ToArray(),
        };
    }

    public object Describe() => Read(w => new
    {
        nx = NX, ny = NY, sub = Sub, tiles = w.Terrain.TileCount,
        spunUp = _state != null,
        layers = _sim.Layers.Select(l => new { name = l.Name, every = (w.Options.EverythingHourly ? Cadence.Hourly : l.Every).ToString() }),
        ranges = w.Terrain.Ranges.Select(r => new { r.Name, r.Enabled, cells = r.CellCount }),
        rotation = w.Options.Rotation, seasons = w.Options.AxialTilt > 0, currents = w.Options.OceanCurrents, sinking = w.Options.AtlanticSinking, leaveCoast = w.Options.CurrentsLeaveCoast,
        hourly = w.Options.EverythingHourly, hurricanes = w.Options.Hurricanes, quakes = w.Options.Quakes, quakeRate = w.Options.QuakeRate,
        gpu = _sim.OnGpu, gpuFound = Gpu.Available, gpuNote = _sim.GpuNote != "" ? _sim.GpuNote : Gpu.Summary,
        basins = Geography.PlanetData.Earth.HurricaneSeas.Select(b => new { b.Name, b.South, b.North, b.West, b.East }),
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
            int hours = 1;
            try
            {
                lock (_gate)
                {
                    if (_sim.OnGpu && !step) hours = Math.Clamp((int)(_hoursPerSecond / 10), 1, 24);      // more at a time saves copying to and from the card
                    _sim.Run(hours);
                }
            }
            catch (WeatherUnstableException e) { Console.WriteLine(e.Message + " Starting over from the saved world."); Restart(); }
            catch (GpuFailedException e) { Console.WriteLine(e.Message + " Starting over from the saved world, on the CPU."); _gpu = false; Restart(); }
            Thread.Yield();
            if (step) continue;
            due = Math.Max(due + hours / (double)_hoursPerSecond, clock.Elapsed.TotalSeconds - 0.25);
            double wait = due - clock.Elapsed.TotalSeconds;
            if (wait > 0.001) Thread.Sleep((int)(Math.Min(wait, 0.5) * 1000)); else Thread.Sleep(0);
        }
    }, stop, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}
