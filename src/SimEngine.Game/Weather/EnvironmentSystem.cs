using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.Events;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Weather;

public readonly record struct CompletedAmount(string InputKind, uint ScopeId, long Quantity);

public sealed record EnvironmentalInput(string WorldId, string ProducerId, long SettlementId, string InputKind,
    uint ScopeId, DateTimeOffset CompletedAtUtc, long Quantity) : ISimulationEvent;

[Flags]
public enum WeatherHazards { None = 0, Drought = 1, Flood = 2, Snowstorm = 4, Heatwave = 8, ColdSnap = 16, Hurricane = 32 }

public readonly record struct HazardChange(DateOnly Date, uint CellId, WeatherHazards Before, WeatherHazards After)
    : ISimulationEvent;

public readonly record struct ProvinceExposure(DateOnly Date, int TemperatureC10, int RainMm10,
    int SnowfallMm10, int RunoffMm10, int FloodAreaE6, Int128 RunoffDecilitres);

/// <summary>
/// Runs the optional simulated weather one hour per hour of game time, which spreads the work of a day over its ticks.
/// <see cref="EnvironmentSystem"/> collects each finished day.
/// </summary>
internal sealed class LiveWeatherSystem(EnvironmentMap map) : ISimulationSystem
{
    internal static StateKey LiveKey { get; } = new("game/environment/live");

    public string Name => "Simulated weather";
    public string Key => "game.weathersim.v1";
    public TickCadence Cadence => TickCadence.Hourly;
    public int Order => -1;
    public IReadOnlyCollection<StateKey> Reads => [];
    public IReadOnlyCollection<StateKey> Writes { get; } = [LiveKey];

    public void Initialize(SimulationState state, IEventBus events, SimulationEngineOptions options, DateTimeOffset currentTime)
    {
        if (options.StartDate.Offset != TimeSpan.Zero || currentTime.Offset != TimeSpan.Zero)
            throw new InvalidDataException("The weather simulation requires a UTC clock.");
        var live = state.GetOrCreateExtension<LiveWeather>();
        if (!live.Enabled) live.Start(map, DateOnly.FromDateTime(options.StartDate.UtcDateTime), options.Seed);
        else if (live.Now > currentTime || live.Now <= currentTime.AddHours(-25))
            throw new InvalidDataException("The saved weather does not match the game's clock.");
    }

    public void Execute(in SimulationContext ctx) =>
        ctx.State.GetOrCreateExtension<LiveWeather>().AdvanceTo(ctx.TickEnd.UtcDateTime);
}

public sealed class EnvironmentSystem(EnvironmentMap map) : ISimulationSystem
{
    public static StateKey ExposureKey { get; } = new("game/environment/exposure");
    public static Variable<ProvinceExposure> Exposure { get; } =
        Variable.FromExtension<EnvironmentState, ProvinceExposure>(ExposureKey, (state, id) => state.Current.Exposure(id.Value));

    public string Name => "Environment";
    public string Key => "game.environment.v1";
    public TickCadence Cadence => TickCadence.Daily;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads { get; } = [LiveWeatherSystem.LiveKey];
    public IReadOnlyCollection<StateKey> Writes { get; } = [ExposureKey];

    public void Initialize(SimulationState state, IEventBus events, SimulationEngineOptions options, DateTimeOffset currentTime)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(events);
        if (options.StartDate.Offset != TimeSpan.Zero || currentTime.Offset != TimeSpan.Zero)
            throw new InvalidDataException("Environment requires a UTC clock.");
        // The profile is the home body's climate. Provinces on other bodies have no weather.
        var provinces = state.Entities.Query<ProvinceComponent>().Where(e => Universe.IsHome(ProvinceId.OfEntity(e.Id)))
            .Select(e => e.Id.Value).ToHashSet();
        if (provinces.Count != 0 && !provinces.SetEquals(map.Provinces.Keys.Concat(map.DisabledProvinces)))
            throw new InvalidDataException($"{map.WorldId}: missing or unknown province in environment grid.");
        var start = DateOnly.FromDateTime(options.StartDate.UtcDateTime);
        var extension = state.GetOrCreateExtension<EnvironmentState>();
        extension.Model ??= new EnvironmentModel(map, start, options.Seed, null, live: LiveWeather.For(state));
        var model = extension.Current;
        if (model.Start != start || model.LastSettledDate != DateOnly.FromDateTime(currentTime.UtcDateTime) || model.Map != map)
            throw new InvalidDataException("Environment profile or dates do not match the engine.");
        events.Subscribe<EnvironmentalInput>(model.Receive);
    }

    public void Execute(in SimulationContext ctx) =>
        ctx.State.GetOrCreateExtension<EnvironmentState>().Current.AdvanceTo(DateOnly.FromDateTime(ctx.TickEnd.UtcDateTime), ctx.Events);
}

public sealed class EnvironmentState
{
    internal EnvironmentModel? Model { get; set; }
    internal EnvironmentModel Current => Model ?? throw new InvalidOperationException("Environment is disabled.");
    public static IEnvironmentView For(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.GetOrCreateExtension<EnvironmentState>().Current;
    }
}

internal sealed record Watermark(long Id, DateTimeOffset CompletedAtUtc);

internal sealed class InputQueue
{
    internal Watermark Last { get; set; } = new(0, DateTimeOffset.MinValue);
    internal SortedSet<EnvironmentalInput> Lines { get; } = new(
        Comparer<EnvironmentalInput>.Create((a, b) => a.SettlementId.CompareTo(b.SettlementId)));
    private readonly HashSet<(string Kind, uint Scope, DateTimeOffset Time)> _intervals = [];

    internal void Enqueue(EnvironmentalInput input)
    {
        if (input.SettlementId <= Last.Id || input.CompletedAtUtc < Last.CompletedAtUtc || Lines.Contains(input) ||
            Lines.GetViewBetween(input with { SettlementId = 0 }, input).Max?.CompletedAtUtc > input.CompletedAtUtc ||
            Lines.GetViewBetween(input, input with { SettlementId = long.MaxValue }).Min?.CompletedAtUtc < input.CompletedAtUtc ||
            !_intervals.Add((input.InputKind, input.ScopeId, input.CompletedAtUtc)))
            throw new InvalidDataException($"Duplicate or out-of-order {input.ProducerId} line {input.SettlementId}.");
        Lines.Add(input);
    }

    internal void Drain(DateTimeOffset cutoff, List<EnvironmentalInput> eligible)
    {
        while (Lines.Min is { } line && line.CompletedAtUtc < cutoff)
        {
            eligible.Add(line);
            Lines.Remove(line);
            _intervals.Remove((line.InputKind, line.ScopeId, line.CompletedAtUtc));
            Last = new(line.SettlementId, line.CompletedAtUtc);
        }
    }
}
