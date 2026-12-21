namespace SimEngine.Game.Weather;

public sealed partial class EarthWeather
{
    private const int Intervals = 6, MaxPasses = 512;
    internal const int MaxDailyCrossingPermille = Intervals * MaxPasses * 600;
    internal int TransportPasses { get; private set; }
    private FourHourState? _fourHour;

    private sealed class FourHourState(int cells, int faces)
    {
        internal readonly (double East, double North)[] Travel = new (double, double)[cells];
        internal readonly double[] Incident = new double[cells];
        internal readonly double[] Air = new double[cells];
        internal readonly double[] Moisture = new double[cells];
        internal readonly double[] Flow = new double[faces];
        internal readonly Int128[] Reserved = new Int128[cells];
        internal readonly Int128[] Lift = new Int128[2 * faces];
        internal readonly double[] Convergence = new double[cells];
    }

    internal void EnableFourHourTransport(BodyMap body)
    {
        _fourHour = new(_area.Length, _boundaries.Length);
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
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < vapour.Length; i++)
                {
                    ref readonly var flow = ref _transport[i];
                    state.Air[i] = Heat.ReducedAirC(i) + flow.AirJm2 * Heat.InverseAirCapacity(i);
                    var available = (Int128)vapour[i] * _area[i] + _remainder[i] + flow.Net - state.Reserved[i];
                    if (available < 0) throw new InvalidDataException("Negative atmospheric volume during transport.");
                    state.Moisture[i] = (double)available / _area[i];
                }
                for (int k = 0; k < _boundaries.Length; k++)
                    TransferFace(state, k, passes);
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
            int crest = CapacityAt(source, Heat.TransportedAirC10(source, state.Air[source]) - cooling);
            double condensed = Math.Max(0, moving - crest) / 2;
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
        double depth = moving * wind + (state.Moisture[a] - state.Moisture[b]) * mixing;
        var volume = checked((Int128)(depth * edge.Area));
        _transport[a].Net -= volume;
        _transport[b].Net += volume;
    }
}
