using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

public sealed record PreviewOptions(ulong Seed, int Days, bool Effects)
{
    public int SpinUpCycles { get; init; }
}
public sealed record PreviewResult(long Revision, EnvironmentModel? Model, int RebuiltCells, EnvironmentProfile? Profile)
{
    public SpinUpResult? SpinUp { get; init; }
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
        _cancel = new();
        var token = _cancel.Token;
        var cache = _cache;
        _running = Task.Run(() => Build(cache, request, token), token);
        return null;
    }

    private static PreviewResult Build(GridCache cache, Request request, CancellationToken token)
    {
        var (revision, project, scenario, options, edit) = request;
        // Warm the clean geometry cache for imported global grids without
        // replacing their original weather data or fixture intersections.
        if (options == null && scenario.Environment?.GridColumns != null)
            project = project with { RebuildGrid = true };
        var profile = cache.Resolve(project, scenario, edit, token);
        EnvironmentModel? model = null;
        SpinUpResult? spinUp = null;
        if (profile != null && options != null)
        {
            if (options.SpinUpCycles != 0)
            {
                spinUp = ClimateSpinUp.Run(profile, scenario.StartDate, options.Seed, options.SpinUpCycles, token);
                if (!spinUp.Converged) return new(revision, null, cache.RebuiltCells, profile) { SpinUp = spinUp };
                profile = profile with { InitialClimate = spinUp.Initial };
            }
            if (!options.Effects) profile = profile with { Layers = [], Bindings = [] };
            model = new(new EnvironmentMap(profile), scenario.StartDate, options.Seed, detailedHeat: true);
            for (var day = 1; day <= options.Days; day++)
            {
                token.ThrowIfCancellationRequested();
                model.AdvanceTo(scenario.StartDate.AddDays(day));
            }
        }
        return new(revision, model, cache.RebuiltCells, profile) { SpinUp = spinUp };
    }

    public void Dispose()
    {
        _cancel?.Cancel();
        _cancel?.Dispose();
    }
}
