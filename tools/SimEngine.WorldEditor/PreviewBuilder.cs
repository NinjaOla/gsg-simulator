using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

public sealed record PreviewOptions(ulong Seed, int Days, bool Effects)
{
    /// <summary>Simulates the weather, from this file. <see cref="StartingWeatherFile.Find"/></summary>
    public string? StartingWeather { get; init; }

    /// <summary>First makes new starting weather with this many years, and saves it as <see cref="SaveStartingWeather"/>.</summary>
    public int StartingYears { get; init; }
    public string? SaveStartingWeather { get; init; }
    public bool UseGpu { get; init; }
    internal bool Simulated => StartingWeather != null || StartingYears > 0;
}
public sealed record PreviewResult(long Revision, EnvironmentModel? Model, int RebuiltCells, EnvironmentProfile? Profile)
{
    /// <summary>The new starting weather, if any was made.</summary>
    public string? StartingWeather { get; init; }
}

// The UI thread owns the queue. Only one worker uses the cache, even when
// several edits arrive while a full grid is being intersected.
public sealed class PreviewBuilder : IDisposable
{
    private sealed record Request(long Revision, WorldProject Project, Scenario Scenario, PreviewOptions? Options, EditChanges? Edit);
    private GridCache _cache = new();
    private CancellationTokenSource? _cancel;
    private Task<PreviewResult>? _running;
    private Request? _pending;
    private long _revision;
    /// <summary>How far a long calculation is. Empty at other times.</summary>
    public string Progress => _progress;
    private volatile string _progress = "";
    /// <summary>The finished grid of the newest request, already while its weather is still being calculated.</summary>
    public EnvironmentProfile? Grid => _grid is { } grid && grid.Revision == _revision ? grid.Profile : null;
    private volatile PreviewResult? _grid;
    public bool Busy => _running != null || _pending != null;

    public void Schedule(WorldProject project, Scenario scenario, PreviewOptions? options, bool rebuild = false,
        EditChanges? edit = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(scenario);
        _cancel?.Cancel();
        if (rebuild) _cache = new();
        _pending = new(++_revision, project, scenario, options, edit);
    }

    public PreviewResult? Poll()
    {
        if (_running is { IsCompleted: false }) return null;
        if (_running is { } finished)
        {
            _running = null;
            _cancel?.Dispose();
            _cancel = null;
            if (!finished.IsCanceled)
            {
                var result = finished.GetAwaiter().GetResult();
                if (result.Revision == _revision) return result;
            }
        }
        if (_pending is not { } request) return null;
        _pending = null;
        _progress = "";
        _cancel = new();
        var token = _cancel.Token;
        var cache = _cache;
        _running = Task.Run(() => Build(cache, request, token), token);
        return null;
    }

    private PreviewResult Build(GridCache cache, Request request, CancellationToken token)
    {
        var (revision, project, scenario, options, edit) = request;
        // Warm the clean geometry cache for imported global grids without
        // replacing their original weather data or fixture intersections.
        if (options == null && scenario.Environment?.GridColumns != null)
            project = project with { RebuildGrid = true };
        var profile = cache.Resolve(project, scenario, edit, token);
        if (!project.Planetary) profile = profile?.WithRegional(scenario.WeatherLayers, project.RadiusKm);
        _grid = new(revision, null, cache.RebuiltCells, profile);
        EnvironmentModel? model = null;
        if (profile != null && options != null && project.Simulated && (project.Planetary || options.Simulated))
            return Planet(cache.RebuiltCells, profile, request, options, token);
        if (profile != null && options != null)
        {
            if (!options.Effects) profile = profile with { Layers = [], Bindings = [] };
            model = new(new EnvironmentMap(profile), scenario.StartDate, options.Seed);
            for (var day = 1; day <= options.Days; day++)
            {
                token.ThrowIfCancellationRequested();
                model.AdvanceTo(scenario.StartDate.AddDays(day));
            }
        }
        return new(revision, model, cache.RebuiltCells, profile);
    }

    private PreviewResult Planet(int cells, EnvironmentProfile profile, Request request, PreviewOptions options, CancellationToken token)
    {
        var (revision, project, scenario, _, _) = request;
        var folder = Directory.CreateTempSubdirectory("world-editor-").FullName;
        try
        {
            var simulated = Path.Combine(folder, "simulated");
            var state = Path.Combine(simulated, "start.state");
            PlanetFiles.Write(project, simulated, options.StartingYears > 0 ? null : options.StartingWeather
                ?? throw new InvalidDataException("Make starting weather for this planet first."));
            SimulatedWeatherFiles Read() => SimulatedWeatherFiles.Read(folder, project.RadiusKm, project.Planet!.YearDays);
            string? made = null;
            if (options.StartingYears > 0)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                StartingWeather.Make(Read(), state, new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), options.StartingYears, options.StartingWeather, options.UseGpu, null,
                    at => _progress = $"Year {at.Year} of {options.StartingYears}, part {at.Part} of 12: {at.AirC:F1} C, " +
                        $"about {Math.Ceiling(clock.Elapsed.TotalMinutes * (1 - at.Done) / at.Done):F0} minutes left", token);
                made = options.SaveStartingWeather;
                if (made != null) File.Copy(state, made, overwrite: true);
            }
            var model = EnvironmentModel.Simulate(new(profile, Read()), scenario.StartDate, options.Seed);
            for (var day = 1; day <= options.Days; day++)
            {
                token.ThrowIfCancellationRequested();
                model.AdvanceTo(scenario.StartDate.AddDays(day));
                _progress = $"Preview: day {day} of {options.Days}";
            }
            return new(revision, model, cells, profile) { StartingWeather = made };
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    public void Dispose()
    {
        _cancel?.Cancel();
        _cancel?.Dispose();
    }
}
