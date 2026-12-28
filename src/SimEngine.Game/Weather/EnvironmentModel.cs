using System.Collections.Immutable;
using SimEngine.Events;

namespace SimEngine.Game.Weather;

public sealed record SourceReading(string Id, string LabelKey, DateOnly Effective, long Input, string Unit,
    Climate Contribution, bool Saturated);
public sealed record ClimateReport(DateOnly Date, uint CellId, WeatherDay Day, WeatherObservation Observation,
    ImmutableArray<SourceReading> Sources, Climate Raw, WeatherFactors Applied, int? ReferenceDepartureC10);

internal sealed class BodyState
{
    internal BodyMap Body { get; }
    internal IWeatherEngine Weather { get; }
    internal LayerState[] Layers { get; }
    private readonly WeatherFactors[] _local;
    private readonly Climate[] _sums;

    internal BodyState(BodyMap body, DateOnly start, ulong seed, LiveWeather? live = null)
    {
        Body = body;
        var bodySeed = seed ^ body.Id;
        if (live != null)
            Weather = new SimulatedWeatherEngine(body, start, live);
        else
        {
            if (body.Regions.Any(r => r.Months.IsEmpty))
                throw new InvalidDataException("This planet has no averages, so it only has simulated weather.");
            Weather = new EarthWeather(body.Regions, start, bodySeed, body.YearDays);
        }
        // The simulated weather makes its own monsoons and storms.
        Layers = live != null ? [] : [.. body.Layers.Select(rule => new LayerState(rule, body, start, bodySeed))];
        var isLocal = Layers.Any(l => l.Cells != null || l.Rule is DecayingField or TimedForce { HasStorms: true });
        _local = isLocal ? new WeatherFactors[body.Cells.Length] : [];
        _sums = isLocal ? new Climate[body.Cells.Length] : [];
    }

    internal void Step(EnvironmentMap map, IEventBus? events)
    {
        var date = Weather.NextDate;
        var global = default(Climate);
        Array.Clear(_sums);
        foreach (var layer in Layers)
        {
            if (layer.Rule is DecayingField field)
            {
                foreach (var (id, m) in layer.Field)
                {
                    var index = map.Locations[id].Index;
                    _sums[index] += LayerState.Strength(field, m.Units);
                }
                continue;
            }
            if (layer.Rule is TimedForce { HasStorms: false }) layer.Settle(date);
            if (layer.Rule is TimedForce { HasStorms: true } || layer.Held == default) continue;
            if (layer.Cells == null) global += layer.Held;
            else
                foreach (var (index, strength) in layer.Cells)
                    _sums[index] += strength == Climate.One ? layer.Held : layer.Held.Scale(strength, Climate.One);
        }
        // Storms come last: the other layers can make them more or less likely.
        foreach (var layer in Layers)
        {
            if (layer.Rule is not TimedForce { HasStorms: true }) continue;
            Int128 risk = 0;
            long area = 0;
            foreach (var (index, _) in layer.Cells ?? [])
            {
                risk += (Int128)_sums[index].StormRiskE6 * Body.Cells[index].AreaM2;
                area += Body.Cells[index].AreaM2;
            }
            layer.SettleStorm(date, checked(global.StormRiskE6 + (area == 0 ? 0 : Climate.Round(risk, area))));
            foreach (var index in layer.Storm) _sums[index] += layer.Held;
        }
        for (var i = 0; i < _local.Length; i++) _local[i] = (global + _sums[i]).Resolve();
        var prior = Weather.Today;
        var factors = global.Resolve();
        var today = Weather.Step(factors, _local);
        if (events == null) return;
        for (var i = 0; i < today.Length; i++)
        {
            var before = prior[i].Hazards;
            var after = today[i].Hazards;
            if (before != after) events.Publish(new HazardChange(date, Body.Cells[i].CellId, before, after));
        }
    }
}

/// <param name="Layer">The layer that makes such storms, such as Gulf hurricanes.</param>
public readonly record struct ActiveStorm(string Layer, int Day, int LatitudeE6, int LongitudeE6);

public interface IEnvironmentView
{
    IEnumerable<ActiveStorm> Storms => [];
    ImmutableArray<uint> WeatherCells => [];
    DateOnly LastSettledDate { get; }
    ImmutableArray<uint> Stations { get; }
    WeatherDay Weather(uint cellId);
    CarbonLedger Ledger(string layerId);
    ClimateReport Inspect(uint cellId);
    ProvinceExposure Exposure(uint provinceId);
}

/// <summary>One world's committed weather. The simulation system owns advancement and ingestion.</summary>
public sealed class EnvironmentModel : IEnvironmentView
{
    internal EnvironmentMap Map { get; }
    /// <summary>The weather simulation behind the readings, or null for the model in the world's profile.</summary>
    internal LiveWeather? Live { get; }
    internal int SolverVersion => Live != null ? LiveSolver : RegionalSolver;
    private const int RegionalSolver = 1, LiveSolver = 100;
    internal DateOnly Start { get; }
    internal BodyState[] Bodies { get; }
    internal Dictionary<string, LayerState> Layers { get; }
    internal SortedDictionary<string, InputQueue> Queues { get; } = new(StringComparer.Ordinal);
    private readonly InputQueue[] _drainOrder;
    private readonly Dictionary<string, long> _reserved = new(StringComparer.Ordinal);
    private readonly List<EnvironmentalInput> _eligible = [];
    public DateOnly LastSettledDate { get; private set; }
    public ImmutableArray<uint> Stations => Map.Stations;
    public ImmutableArray<uint> WeatherCells => Map.WeatherCells;
    public IEnumerable<ActiveStorm> Storms => Layers.Values.Where(l => l.StormDay > 0).OrderBy(l => l.Rule.Id, StringComparer.Ordinal)
        .Select(l => new ActiveStorm(l.Rule.Id, l.StormDay, Map.Cells[l.StormCell].LatitudeE6, Map.Cells[l.StormCell].LongitudeE6));

    public EnvironmentModel(EnvironmentMap map, DateOnly start, ulong seed) : this(map, start, seed, null) { }

    /// <summary>The simulated weather of a game, without the game around it.</summary>
    public static EnvironmentModel Simulate(EnvironmentMap map, DateOnly start, ulong seed)
    {
        var live = new LiveWeather();
        live.Start(map, start, seed);
        return new(map, start, seed, null, live);
    }

    /// <summary>Wind near the ground in m/s at this moment, or null if only daily averages of the climate are known.</summary>
    public (float East, float North)? Wind(uint cellId) => Live?.Wind(Map.Locations[cellId].Index);

    internal EnvironmentModel(EnvironmentMap map, DateOnly start, ulong seed, EnvironmentSnapshot? saved, LiveWeather? live = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        Map = map;
        Start = start;
        Live = live;
        LastSettledDate = saved?.LastSettledDate ?? start;
        Bodies = [.. map.Bodies.Select(body => new BodyState(body, start, seed, live))];
        Layers = Bodies.SelectMany(b => b.Layers).ToDictionary(l => l.Rule.Id, StringComparer.Ordinal);
        if (live == null)
            foreach (var b in map.Bindings.Values) Queues.TryAdd(b.ProducerId, new());
        _drainOrder = [.. Queues.Values];
        if (saved == null)
        {
            foreach (var body in Bodies) body.Step(map, null);
        }
        else
            saved.Restore(this);
    }

    public WeatherDay Weather(uint cellId)
    {
        var (body, index) = Map.Locations[cellId];
        return Bodies[body].Weather.Today[index];
    }

    public CarbonLedger Ledger(string layerId) => Layers[layerId].Rule is LaggedStock
        ? Layers[layerId].Carbon : throw new ArgumentException("Not a stock.", nameof(layerId));

    public ClimateReport Inspect(uint cellId)
    {
        var (body, index) = Map.Locations[cellId];
        var state = Bodies[body];
        var sources = ImmutableArray.CreateBuilder<SourceReading>();
        var sum = default(Climate);
        foreach (var l in state.Layers)
        {
            var rule = l.Rule;
            var strength = l.StrengthAt(index);
            if (strength == 0) continue;
            var input = l.Phase;
            var value = l.Held.Scale(strength, Climate.One);
            var unit = "years";
            if (rule is LaggedStock)
            {
                input = l.Carbon.ClosingTonnes;
                unit = "tCO2";
            }
            if (rule is TimedForce)
            {
                input = Climate.Round((Int128)strength * l.StrengthE6, Climate.One * 10_000L);
                unit = "%";
            }
            if (rule is DecayingField field)
            {
                input = l.Field.GetValueOrDefault(cellId).Units;
                unit = "units";
                value = LayerState.Strength(field, input);
            }
            sum += value;
            if (!rule.Hidden)
                sources.Add(new(rule.Id, rule.LabelKey, l.Effective, input, unit, value,
                    l.Carbon.Saturated || (rule is DecayingField f && input >= f.CapacityUnitsPerCell)));
        }
        var day = state.Weather.Today[index];
        var observation = state.Weather.Observations[index];
        return new(LastSettledDate, cellId, day, observation, sources.ToImmutable(), sum, sum.Resolve(),
            day.TemperatureC10 - observation.NormalC10);
    }

    public ProvinceExposure Exposure(uint provinceId)
    {
        long area = 0;
        Int128 temperature = 0, rain = 0, snow = 0, runoff = 0, flooded = 0;
        foreach (var (id, weight) in Map.Provinces[provinceId])
        {
            var day = Weather(id);
            area = checked(area + weight);
            temperature += (Int128)weight * day.TemperatureC10;
            rain += (Int128)weight * day.RainMm10;
            snow += (Int128)weight * day.SnowfallMm10;
            runoff += (Int128)weight * day.RunoffMm10;
            if (day.FloodRisk) flooded += weight;
        }
        int Mean(Int128 sum) => checked((int)Climate.Round(sum, area));
        return new(LastSettledDate, Mean(temperature), Mean(rain), Mean(snow), Mean(runoff), Mean(flooded * Climate.One), runoff);
    }

    internal void Receive(EnvironmentalInput line)
    {
        var binding = Map.Validate(line);
        if (Live != null) return; // nothing acts on the simulated weather yet
        if (line.InputKind == "co2.removedTonnes")
        {
            var rule = Map.Layers[binding.LayerId];
            var layer = Layers[rule.Id];
            var total = checked(_reserved.GetValueOrDefault(rule.Id) + line.Quantity);
            if (rule is LaggedStock s && (Int128)total + layer.Removed + s.MonthlyUptakeTonnes >= layer.Carbon.ClosingTonnes)
                throw new InvalidDataException($"{rule.Id}: infeasible verified removal.");
            Queues[line.ProducerId].Enqueue(line);
            _reserved[rule.Id] = total;
        }
        else
            Queues[line.ProducerId].Enqueue(line);
    }

    private void Reduce(DateOnly date)
    {
        _eligible.Clear();
        var cutoff = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        foreach (var queue in _drainOrder) queue.Drain(cutoff, _eligible);
        _eligible.Sort(static (a, b) =>
        {
            var order = string.CompareOrdinal(a.ProducerId, b.ProducerId);
            if (order == 0) order = a.ScopeId.CompareTo(b.ScopeId);
            if (order == 0) order = a.CompletedAtUtc.CompareTo(b.CompletedAtUtc);
            return order == 0 ? a.SettlementId.CompareTo(b.SettlementId) : order;
        });
        foreach (var line in _eligible)
        {
            var binding = Map.Bindings[(line.ProducerId, line.InputKind)];
            var layer = Layers[binding.LayerId];
            switch (line.InputKind)
            {
                case "co2.emittedTonnes":
                    layer.Emitted = checked(layer.Emitted + line.Quantity);
                    break;
                case "co2.removedTonnes":
                    layer.Removed = checked(layer.Removed + line.Quantity);
                    _reserved[binding.LayerId] -= line.Quantity;
                    break;
                case "corruption.depositedUnits":
                    if (binding.Scope == "province")
                        LayerState.Distribute(layer.Field, Map.Provinces[line.ScopeId], line.Quantity);
                    else
                        layer.Deposit(line.ScopeId, line.Quantity);
                    break;
            }
        }
    }

    public void AdvanceTo(DateOnly date, IEventBus? events = null, Action<EnvironmentModel>? onDay = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(date, LastSettledDate);
        while (LastSettledDate < date)
        {
            var next = LastSettledDate.AddDays(1);
            Reduce(next);
            foreach (var body in Bodies)
            {
                foreach (var layer in body.Layers) layer.Update(next, Start.Year);
                body.Step(Map, events);
            }
            LastSettledDate = next;
            onDay?.Invoke(this);
        }
    }
}
