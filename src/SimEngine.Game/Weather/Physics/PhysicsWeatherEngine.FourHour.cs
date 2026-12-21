namespace SimEngine.Game.Weather;

public readonly record struct MoistureInterval(int Passes, int OpeningAirC10, int AirC10, int CapacityMm10,
    double AvailableMm10, double RidgeMm10, double SaturationMm10, double ConvergencePermille, double AboveHours, double ExcessExportMm10)
{
    public double LowLevelMm10 { get; init; }
    public double ReturnMm10 { get; init; }
    public double MixingMm10 { get; init; }
}

internal sealed partial class PhysicsWeatherEngine
{
    private const int Intervals = 6, MaxPasses = 512;
    internal const int MaxDailyCrossingPermille = Intervals * MaxPasses * 600;
    internal int TransportPasses { get; private set; }
    private FourHourState? _fourHour;

    private sealed class FourHourState(int cells, int faces, bool saturation, bool moistAscent)
    {
        internal readonly bool MoistAscent = moistAscent;
        internal readonly Int128[]? Saturation = saturation ? new Int128[cells] : null;
        internal readonly (double East, double North)[] Travel = new (double, double)[cells];
        internal readonly double[] Incident = new double[cells];
        internal readonly double[] Air = new double[cells];
        internal readonly double[] Moisture = new double[cells];
        internal readonly double[] Flow = new double[faces];
        internal readonly Int128[] Reserved = new Int128[cells];
        internal readonly Int128[] Lift = new Int128[2 * faces];
        internal readonly double[] Convergence = new double[cells];
        internal Dictionary<int, MoistureInterval[]>? Trace;
        internal int Interval;
    }

    internal ReadOnlyMemory<MoistureInterval> TrackIntervals(int index)
    {
        var state = _fourHour ?? throw new InvalidOperationException("Interval tracing requires four-hour transport.");
        state.Trace ??= [];
        if (!state.Trace.TryGetValue(index, out var rows)) state.Trace[index] = rows = new MoistureInterval[Intervals];
        return rows;
    }

    private double TransportedAir(int i) => Heat!.ReducedAirC(i) + _transport[i].AirJm2 * Heat.InverseAirCapacity(i);

    private Int128 Available(int i, int vapour, FourHourState state) =>
        (Int128)vapour * _area[i] + _remainder[i] + _transport[i].Net - state.Reserved[i];

    internal void EnableFourHourTransport(BodyMap body, bool saturation, bool moistAscent)
    {
        _fourHour = new(_area.Length, _boundaries.Length, saturation, moistAscent);
        Heat!.MultiPass = true;
        for (int i = 0; i < _momentum.Length; i++) _momentum[i] = Momentum(body, i, 86400d / Intervals);
    }

    // Keep the opening heat and vapour stores intact for the single daily settlement.
    // Each interval sees all previous transfers, including changes to thermal pressure.
    private void TransportFourHours(int[] vapour, FourHourState state)
    {
        Array.Clear(_transport);
        if (_components != null) Array.Clear(_components);
        Array.Clear(Heat!.Crossings);
        Array.Clear(state.Travel);
        Array.Clear(state.Reserved);
        if (state.Saturation != null) Array.Clear(state.Saturation);
        Array.Clear(state.Lift);
        Array.Clear(state.Convergence);
        TransportPasses = 0;
        for (int interval = 0; interval < Intervals; interval++)
        {
            DiagnosePressure(0, default, []);
            for (int i = 0; i < _travel.Length; i++)
            {
                state.Travel[i].East += _travel[i].East;
                state.Travel[i].North += _travel[i].North;
            }
            int passes = PrepareInterval(state);
            TransportPasses += passes;
            state.Interval = interval;
            if (state.Trace != null)
                foreach (var rows in state.Trace.Values) rows[interval] = default;
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < vapour.Length; i++)
                {
                    state.Air[i] = TransportedAir(i);
                    var available = Available(i, vapour[i], state);
                    if (available < 0) throw new InvalidDataException("Negative atmospheric volume during transport.");
                    if (state.Saturation != null)
                    {
                        // Hold condensable volume here, not on a ridge or in the next donor field.
                        // Net still includes it until daily precipitation releases its latent heat.
                        int capacity = CapacityAt(i, Heat.TransportedAirC10(i, state.Air[i]));
                        Int128 limit = (Int128)capacity * _area[i];
                        if (available > limit)
                        {
                            state.Saturation[i] += available - limit;
                            state.Reserved[i] += available - limit;
                            available = limit;
                        }
                    }
                    state.Moisture[i] = (double)available / _area[i];
                }
                if (state.Trace != null)
                    foreach (var (i, rows) in state.Trace)
                    {
                        int capacity = CapacityAt(i, Heat.TransportedAirC10(i, state.Air[i]));
                        ref var row = ref rows[interval];
                        row = row with { CapacityMm10 = capacity, AboveHours = row.AboveHours +
                            (state.Moisture[i] > capacity ? 4d / passes : 0) };
                    }
                for (int k = 0; k < _boundaries.Length; k++)
                    TransferFace(state, k, passes);
            }
            if (state.Trace != null)
                foreach (var (i, rows) in state.Trace)
                {
                    int air = Heat.TransportedAirC10(i, TransportedAir(i));
                    Int128 held = state.Saturation?[i] ?? 0;
                    rows[interval] = new(passes, _today[i].TemperatureC10, air, CapacityAt(i, air),
                        (double)Available(i, vapour[i], state) / _area[i], (double)(state.Reserved[i] - held) / _area[i], (double)held / _area[i],
                        state.Convergence[i], rows[interval].AboveHours, rows[interval].ExcessExportMm10)
                    {
                        LowLevelMm10 = rows[interval].LowLevelMm10, ReturnMm10 = rows[interval].ReturnMm10,
                        MixingMm10 = rows[interval].MixingMm10,
                    };
                }
        }
        for (int i = 0; i < _travel.Length; i++)
        {
            var travel = _travel[i] = state.Travel[i];
            _drift[i] = new(i, 0, (int)Math.Round(travel.East / 8640), (int)Math.Round(travel.North / 8640));
            _transport[i].Convergence = (int)Math.Round(state.Convergence[i]);
        }
    }

    private int PrepareInterval(FourHourState state)
    {
        Array.Clear(state.Incident);
        for (int k = 0; k < _boundaries.Length; k++)
        {
            ref readonly var edge = ref _boundaries[k];
            var face = edge.Face;
            int a = edge.A, b = edge.B;
            double metres = ((_travel[a].East + _travel[b].East) * face.East +
                (_travel[a].North + _travel[b].North) * face.North) / 2;
            double wind = metres / face.Metres * edge.SweepRatio * edge.Mixing;
            state.Flow[k] = wind;
            state.Incident[a] += Math.Abs(wind);
            state.Incident[b] += Math.Abs(wind);
            state.Convergence[a] -= wind;
            state.Convergence[b] += wind;
        }
        // Subdivide rather than discarding travel. At most 60% advective
        // exchange per pass, plus the interval's share of daily diffusion.
        double peak = 0;
        foreach (double incident in state.Incident) peak = Math.Max(peak, incident);
        if (!double.IsFinite(peak) || peak > MaxPasses * 600)
            throw new InvalidDataException($"Four-hour transport exceeds {MaxPasses} stable passes ({peak} per mille).");
        for (int k = 0; k < _boundaries.Length; k++)
        {
            int index = _boundaries[k].Crossing;
            if (index == 0) continue;
            ref var crossing = ref Heat!.Crossings[Math.Abs(index) - 1];
            crossing = crossing with { FromAToBPermille = crossing.FromAToBPermille +
                Math.Sign(index) * (int)Math.Round(state.Flow[k]) };
        }
        return Math.Max(1, (int)Math.Ceiling(peak / 600));
    }

    private void TransferFace(FourHourState state, int k, int passes)
    {
        ref readonly var edge = ref _boundaries[k];
        int a = edge.A, b = edge.B;
        double wind = state.Flow[k] / (1000 * passes);
        double mixing = (edge.Mixing / 6) / (1000d * Intervals * passes);
        double capacity = 1 / Math.Max(Heat!.InverseAirCapacity(a), Heat.InverseAirCapacity(b));
        double joules = (state.Air[a] - state.Air[b]) * (Math.Abs(wind) + mixing) * capacity * edge.Area;
        _transport[a].AirJm2 -= joules / _area[a];
        _transport[b].AirJm2 += joules / _area[b];

        int source = wind >= 0 ? a : b;
        double moving = state.Moisture[source];
        int cooling = wind >= 0 ? edge.CoolingFromA : edge.CoolingFromB;
        if (cooling > 0 && wind != 0)
        {
            int air = Heat.TransportedAirC10(source, state.Air[source]);
            int crest = CapacityAt(source, air - cooling);
            double condensed = Math.Max(0, moving - crest) / 2;
            if (state.MoistAscent && moving > crest)
            {
                // Invert the doubling per 100 tenths to reach saturation dry, then
                // cool the rest of the climb at 6.5 K/km and retain all condensate.
                double dry = Math.Clamp(100 * Math.Log2(CapacityAt(source, air) / moving), 0, cooling);
                int loss = (int)Math.Round(dry + (cooling - dry) * (6.5 / 9.8));
                condensed = Math.Max(0, moving - CapacityAt(source, air - loss));
            }
            moving -= condensed;
            // Reserve exact volume before the next pass. Keep fractional depths
            // separate for the two slopes if the wind turns during the day.
            var lifted = checked((Int128)(condensed * Math.Abs(wind) * edge.Area));
            state.Reserved[source] += lifted;
            ref var pending = ref state.Lift[2 * k + (wind < 0 ? 1 : 0)];
            pending += lifted;
            int uplift = checked((int)(pending / _area[source]));
            pending -= (Int128)uplift * _area[source];
            _transport[source].Uplift += uplift;
            ref var crossing = ref Heat.Crossings[Math.Abs(edge.Crossing) - 1];
            crossing = crossing with { UpliftMm10 = crossing.UpliftMm10 + uplift };
        }
        if (state.Trace != null && state.Trace.TryGetValue(source, out var rows))
        {
            // Gross advective excess after crest removal, not net flux or a parcel count.
            ref var row = ref rows[state.Interval];
            double excess = Math.Max(0, moving - row.CapacityMm10) * Math.Abs(wind) * edge.Area / _area[source];
            row = row with { ExcessExportMm10 = row.ExcessExportMm10 + excess };
        }
        // Fixed-mass columns already return air at the receiver's temperature.
        // Return the humidity common to both streams, leaving the moist anomaly
        // to travel downwind. Only the low-level stream climbs the ridge.
        double returning = state.Saturation == null ? 0 : Math.Min(moving, state.Moisture[wind >= 0 ? b : a]);
        double diffusion = (state.Moisture[a] - state.Moisture[b]) * mixing;
        double depth = (moving - returning) * wind + diffusion;
        if (state.Trace != null)
        {
            TraceFlux(state, a, -(double)edge.Area / _area[a], moving * wind, -returning * wind, diffusion);
            TraceFlux(state, b, (double)edge.Area / _area[b], moving * wind, -returning * wind, diffusion);
        }
        var volume = checked((Int128)(depth * edge.Area));
        _transport[a].Net -= volume;
        _transport[b].Net += volume;
    }

    private static void TraceFlux(FourHourState state, int i, double scale, double low, double upper, double mixing)
    {
        if (!state.Trace!.TryGetValue(i, out var rows)) return;
        ref var row = ref rows[state.Interval];
        row = row with { LowLevelMm10 = row.LowLevelMm10 + scale * low,
            ReturnMm10 = row.ReturnMm10 + scale * upper, MixingMm10 = row.MixingMm10 + scale * mixing };
    }
}
