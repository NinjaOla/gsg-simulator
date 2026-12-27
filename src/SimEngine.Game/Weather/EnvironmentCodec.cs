using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Random;
using SimEngine.State;
using SimEngine.State.Serialization;

namespace SimEngine.Game.Weather;

[method: JsonConstructor]
internal readonly record struct StreamPosition(ulong A, ulong B, ulong C, ulong D)
{
    internal static StreamPosition Capture(IDeterministicRandom rng)
    {
        var (a, b, c, d) = rng.SnapshotState();
        return new(a, b, c, d);
    }

    internal void Restore(IDeterministicRandom rng)
    {
        if ((A | B | C | D) == 0) throw new InvalidDataException("Invalid weather random stream.");
        rng.RestoreState(A, B, C, D);
    }
}

[method: JsonConstructor]
internal readonly record struct CellSnapshot(uint CellId, WeatherDay Day, WeatherObservation Observation);
[method: JsonConstructor]
internal readonly record struct FieldSnapshot(uint CellId, Material Material);
internal sealed record WeatherSnapshot(uint BodyId, StreamPosition Local, CellSnapshot[] Cells)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int[]? VapourMm10 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long[]? VapourRemainder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HeatSnapshot? Heat { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WindVelocity[]? Wind { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double[]? AdvectedPressurePa { get; init; }
}
internal sealed record LayerSnapshot(string Id, CarbonLedger Carbon, long Emitted, long Removed,
    FieldSnapshot[] Field)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TimingSnapshot? Timing { get; init; }
}
/// <summary>Where a <see cref="TimedForce"/> is in its swing or storm.</summary>
internal sealed record TimingSnapshot(StreamPosition Stream, int SwingE6, int StormDay, int StormDays, uint StormCell);
internal sealed record QueueSnapshot(string ProducerId, Watermark Last, EnvironmentalInput[] Lines);
internal sealed record EnvironmentSnapshot(int Version, string WorldId, DateOnly Start, DateOnly LastSettledDate,
    WeatherSnapshot[] Bodies, LayerSnapshot[] Layers, QueueSnapshot[] Queues)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WeatherSnapshot[]? Comparison { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProfileHash { get; init; }

    internal static EnvironmentSnapshot Capture(EnvironmentModel model) => new(model.SolverVersion, model.Map.WorldId,
        model.Start, model.LastSettledDate, [.. model.Bodies.Select(b => b.Weather.Capture(b.Body))],
        [.. model.Layers.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new LayerSnapshot(p.Key,
            p.Value.Carbon, p.Value.Emitted, p.Value.Removed,
            [.. p.Value.Field.OrderBy(m => m.Key).Select(m => new FieldSnapshot(m.Key, m.Value))]) { Timing = p.Value.CaptureTiming() })],
        [.. model.Queues.Select(p => new QueueSnapshot(p.Key, p.Value.Last, [.. p.Value.Lines]))])
    {
        Comparison = model.HasComparison ? [.. model.Bodies.Select(b => b.Comparison!.Capture(b.Body))] : null,
        ProfileHash = model.Map.ProfileHash,
    };

    internal void Restore(EnvironmentModel model)
    {
        if (Version != model.SolverVersion || ProfileHash != model.Map.ProfileHash ||
            Start > LastSettledDate || LastSettledDate == DateOnly.MaxValue ||
            Comparison?.Length != (model.HasComparison ? Bodies.Length : (int?)null) ||
            WorldId != model.Map.WorldId || Bodies.Length != model.Bodies.Length ||
            !Layers.Select(l => l.Id).SequenceEqual(model.Layers.Keys.Order(StringComparer.Ordinal)) ||
            !Queues.Select(q => q.ProducerId).SequenceEqual(model.Queues.Keys))
            throw new InvalidDataException("Environment save does not match the profile.");
        foreach (var layer in Layers)
            model.Layers[layer.Id].Restore(layer, Start, LastSettledDate, model.Map);
        for (var i = 0; i < Bodies.Length; i++)
        {
            var body = model.Bodies[i];
            if (body.Heat is { } heat)
                foreach (var layer in body.Layers)
                    if (layer.Rule is DecayingField { EffectsAtCapacity: not null } field)
                        foreach (var (id, m) in layer.Field)
                            heat.Add(model.Map.Locations[id].Index, LayerState.ThermalStrength(field, m.Units));
            body.Weather.Restore(body.Body, Bodies[i], LastSettledDate);
            if (Comparison != null) model.Bodies[i].Comparison!.Restore(model.Bodies[i].Body, Comparison[i], LastSettledDate);
        }
        foreach (var queue in Queues)
        {
            if (queue.Last.Id < 0 || queue.Last.CompletedAtUtc.Offset != TimeSpan.Zero ||
                (queue.Last.Id == 0 && queue.Last.CompletedAtUtc != DateTimeOffset.MinValue) ||
                (queue.Last.Id > 0 && DateOnly.FromDateTime(queue.Last.CompletedAtUtc.UtcDateTime) >= LastSettledDate))
                throw new InvalidDataException("Invalid environmental watermark.");
            model.Queues[queue.ProducerId].Last = queue.Last;
            foreach (var line in queue.Lines)
            {
                if (line == null || line.ProducerId != queue.ProducerId)
                    throw new InvalidDataException("Invalid environmental line owner.");
                model.Receive(line);
            }
        }
    }
}

/// <summary>Saves the weather simulation to the last digit. Must be read before <see cref="EnvironmentCodec"/>.</summary>
internal sealed class LiveWeatherCodec(EnvironmentMap map) : IStateSectionCodec
{
    private sealed record Payload(ulong Seed, byte[] World);

    public string SectionType => "SimEngine.Game.WeatherSim.v1";
    public bool IsRequired => true;

    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options)
    {
        var live = LiveWeather.For(state) ?? throw new InvalidOperationException("The weather simulation has not started.");
        return JsonSerializer.SerializeToElement(new Payload(live.Seed, live.Save()), EnvironmentCodec.Json);
    }

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        try
        {
            var saved = payload.Deserialize<Payload>(EnvironmentCodec.Json) ?? throw new InvalidDataException("Missing weather section.");
            state.GetOrCreateExtension<LiveWeather>().Load(map, saved.Seed, saved.World);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("Corrupt weather section.", e);
        }
    }
}

public sealed class EnvironmentCodec(EnvironmentMap map) : IStateSectionCodec
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
    public string SectionType => "SimEngine.Game.Environment.v1";
    public bool IsRequired => true;

    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.SerializeToElement(EnvironmentSnapshot.Capture(state.GetOrCreateExtension<EnvironmentState>().Current), Json);
    }

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(state);
        try
        {
            var saved = payload.Deserialize<EnvironmentSnapshot>(Json)
                ?? throw new InvalidDataException("Missing environment section.");
            if (saved.Layers.Any(l => l == null) || saved.Bodies.Any(b => b == null) || saved.Queues.Any(q => q == null)
                || saved.Comparison?.Any(b => b == null) == true)
                throw new InvalidDataException("Null environment entry.");
            state.GetOrCreateExtension<EnvironmentState>().Model = new(map, saved.Start, 0, saved, live: LiveWeather.For(state));
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Corrupt environment section at {e.Path}.", e);
        }
    }
}
