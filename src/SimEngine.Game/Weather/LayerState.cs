using System.Collections.Immutable;
using System.Text.Json.Serialization;
using SimEngine.Random;

namespace SimEngine.Game.Weather;

[method: JsonConstructor]
public readonly record struct CarbonLedger(long OpeningTonnes, long EmittedTonnes, long RemovedTonnes,
    long UptakeTonnes, long ClosingTonnes, long TargetMC, long ResponseMC, long Remainder, bool Saturated);

[method: JsonConstructor]
internal readonly record struct Material(long Units, int DecayRemainder, int ExportRemainder);

internal sealed class LayerState
{
    internal EnvironmentLayer Rule { get; }
    internal DateOnly Effective { get; private set; }
    internal long Phase { get; private set; }
    internal CarbonLedger Carbon { get; private set; }
    internal long Emitted { get; set; }
    internal long Removed { get; set; }
    internal Climate Held { get; private set; }
    internal Dictionary<uint, Material> Field { get; private set; } = [];
    private Dictionary<uint, Material> _next = [];
    private readonly Dictionary<uint, ImmutableArray<Link>> _links = [];

    /// <summary>Where it acts and how strongly, by index. Null is everywhere.</summary>
    internal (int Index, int StrengthE6)[]? Cells { get; }
    /// <summary>Of a <see cref="TimedForce"/> today.</summary>
    internal int StrengthE6 { get; private set; }
    /// <summary>Indices of the cells in the storm. Empty without one.</summary>
    internal int[] Storm { get; private set; } = [];
    internal int StormDay { get; private set; }
    internal uint StormCell { get; private set; }
    private int _stormDays;
    private int _swingE6;
    private readonly int _pushE6;
    private readonly Xoshiro256StarStar? _random;
    private readonly BodyMap _body;
    private readonly DateOnly _start;

    internal LayerState(EnvironmentLayer rule, BodyMap body, DateOnly start, ulong seed)
    {
        Rule = rule;
        Effective = _start = start;
        _body = body;
        if (rule.CellIds != null || rule.Region != null)
        {
            var strengths = rule is TimedForce { StrengthsE6: { } own } ? rule.CellIds!.Value.Zip(own).ToDictionary(c => c.First, c => c.Second) : null;
            Cells = [.. body.Cells.Select((cell, i) => (cell, i)).Where(c => rule.Includes(c.cell)).Select(c => (c.i, strengths?[c.cell.CellId] ?? Climate.One))];
        }
        switch (rule)
        {
            case PeriodicCurve c:
                SetPhase(c, 0);
                break;
            case LaggedStock s:
                SetCarbon(s, s.InitialTonnes, s.InitialResponseMC, 0, opening: true);
                break;
            case TimedForce t:
                // Every layer has its own dice, so adding one does not change the others.
                _random = new Xoshiro256StarStar(rule.Id.Aggregate(seed ^ 14_695_981_039_346_656_037, (hash, c) => (hash ^ c) * 1_099_511_628_211));
                // A push that keeps the usual swing at 0.4 of the full strength, however long it takes.
                if (t.SwingDays > 0) _pushE6 = (int)Math.Round(Climate.One * 2 / 3.0 * Math.Sqrt(1 - Math.Pow(1 - 1.0 / t.SwingDays, 2)));
                break;
            case DecayingField f:
                foreach (var d in f.Initial) Add(Field, d.CellId, d.Units);
                if (f.SpreadE6 == 0) break;
                var valid = body.Cells.Where(f.Includes).Select(c => c.CellId).ToHashSet();
                foreach (var cell in body.Cells.Where(f.Includes))
                    _links.Add(cell.CellId, [.. cell.Neighbors.Where(n => valid.Contains(n.CellId)).OrderBy(n => n.CellId)]);
                break;
        }
    }

    internal int StrengthAt(int index)
    {
        if (Rule is TimedForce { HasStorms: true }) return Storm.Contains(index) ? Climate.One : 0;
        if (Cells == null) return Climate.One;
        foreach (var (cell, strength) in Cells)
            if (cell == index) return strength;
        return 0;
    }

    /// <summary>A <see cref="TimedForce"/> without storms, once for each day of weather.</summary>
    internal void Settle(DateOnly date)
    {
        var rule = (TimedForce)Rule;
        if (rule.SwingDays > 0)
            _swingE6 = Math.Clamp((int)((long)_swingE6 * (rule.SwingDays - 1) / rule.SwingDays) + _random!.NextInt32(-_pushE6, _pushE6 + 1), -Climate.One, Climate.One);
        Hold(date);
    }

    private void Hold(DateOnly date)
    {
        var rule = (TimedForce)Rule;
        Effective = date;
        StrengthE6 = rule.HasStorms ? StormDay > 0 ? Climate.One : 0 :
            rule.SwingDays > 0 ? _swingE6 :
            !rule.MonthsE6.IsEmpty ? rule.MonthsE6[WeatherSim.YearPart.Of(date, _body.YearDays).Index] :
            rule.CycleYears > 0 ? AlongCycle(rule, date) : Climate.One;
        Held = StrengthE6 == Climate.One ? rule.Weighted(rule.Force) : rule.Weighted(rule.Force.Scale(StrengthE6, Climate.One));
    }

    private int AlongCycle(TimedForce rule, DateOnly date)
    {
        var length = (long)rule.CycleYears * _body.YearDays;
        var day = ((long)rule.StartYear * _body.YearDays + date.DayNumber - _start.DayNumber) % length;
        var (part, rest) = Math.DivRem(day * (rule.CurveE6.Length - 1), length);
        return (int)Climate.Round((Int128)rule.CurveE6[(int)part] * (length - rest) + (Int128)rule.CurveE6[(int)part + 1] * rest, length);
    }

    internal void SettleStorm(DateOnly date, long riskE6)
    {
        var rule = (TimedForce)Rule;
        if (StormDay > 0 && StormDay < _stormDays) StormDay++;
        else
        {
            StormDay = 0;
            Storm = [];
            var part = WeatherSim.YearPart.Of(date, _body.YearDays);
            // Storms are given per month. With another year they stay as frequent.
            var days = _body.YearDays == WeatherSim.YearPart.Earth ? part.Days : 30;
            var chance = Int128.Min((Int128)rule.ChancePerMonthE6[part.Index] * Int128.Max(0, (Int128)Climate.One + riskE6) / Climate.One, (long)Climate.One * days);
            if (_random!.NextInt64(0, (long)Climate.One * days) < chance)
            {
                StormDay = 1;
                _stormDays = _random.NextInt32(rule.ShortestStorm, rule.LongestStorm + 1);
                StormCell = _body.Cells[Cells == null ? _random.NextInt32(0, _body.Cells.Length) : Cells[_random.NextInt32(0, Cells.Length)].Index].CellId;
                Storm = Around(StormCell, rule.StormRadius);
            }
        }
        Hold(date);
    }

    private int[] Around(uint centre, double radius)
    {
        var (x, y, z) = Direction(_body.Cells.First(c => c.CellId == centre));
        var least = Math.Cos(radius);
        return [.. _body.Cells.Select((c, i) => (Cell: c, Index: i)).Where(c =>
        {
            if (c.Cell.CellId == centre) return true;
            var (u, v, w) = Direction(c.Cell);
            return x * u + y * v + z * w >= least;
        }).Select(c => c.Index)];
        static (double, double, double) Direction(ClimateCell c)
        {
            double lat = c.LatitudeE6 * Math.PI / 180e6, lon = c.LongitudeE6 * Math.PI / 180e6;
            return (Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
        }
    }

    internal TimingSnapshot? CaptureTiming() => Rule is TimedForce
        ? new(StreamPosition.Capture(_random!), _swingE6, StormDay, _stormDays, StormCell) : null;

    internal void Update(DateOnly date, int startYear)
    {
        switch (Rule)
        {
            case PeriodicCurve c when date.DayOfYear == 1:
                SetPhase(c, date.Year - startYear);
                break;
            case LaggedStock s when date.Day == 1:
                SetCarbon(s, Carbon.ClosingTonnes, Carbon.ResponseMC, Carbon.Remainder, opening: false);
                break;
            case DecayingField f:
                Transport(f);
                break;
            default:
                return;
        }
        Effective = date;
    }

    private static long Interpolate(ImmutableArray<Knot> curve, long x)
    {
        if (x <= curve[0].X) return curve[0].MC;
        for (var i = 1; i < curve.Length; i++)
        {
            var b = curve[i];
            if (x > b.X) continue;
            var a = curve[i - 1];
            return Climate.Round((Int128)a.MC * (b.X - x) + (Int128)b.MC * (x - a.X), b.X - a.X);
        }
        return curve[^1].MC;
    }

    private void SetPhase(PeriodicCurve c, int years)
    {
        Phase = (((long)c.InitialPhaseYears + years) % c.PeriodYears + c.PeriodYears) % c.PeriodYears;
        Held = c.Weighted(new(Interpolate(c.Knots, Phase) - Interpolate(c.Knots, c.ReferencePhaseYears)));
    }

    private void SetCarbon(LaggedStock s, long stock, long response, long remainder, bool opening)
    {
        var uptake = opening ? 0 : s.MonthlyUptakeTonnes;
        var closing = checked(stock + Emitted - Removed - uptake);
        if (closing <= 0) throw new InvalidDataException($"{s.Id}: nonpositive closing stock.");
        var target = Interpolate(s.Knots, closing);
        if (!opening)
        {
            var delta = Math.DivRem(checked(target - response + remainder), s.ResponseMonths, out remainder);
            response = checked(response + delta);
        }
        Carbon = new(stock, Emitted, Removed, uptake, closing, target, response, remainder,
            closing < s.Knots[0].X || closing > s.Knots[^1].X);
        Held = s.Weighted(new(response));
        Emitted = Removed = 0;
    }

    internal void Deposit(uint cellId, long units) => Add(Field, cellId, units);

    private static void Add(Dictionary<uint, Material> field, uint cellId, long units)
    {
        if (units == 0) return;
        var existing = field.GetValueOrDefault(cellId);
        field[cellId] = existing with { Units = checked(existing.Units + units) };
    }

    private static long Transfer(long units, int rate, int carry, out int remainder)
    {
        var (amount, rest) = Int128.DivRem((Int128)units * rate + carry, Climate.One);
        remainder = (int)rest;
        return (long)amount;
    }

    private void Transport(DecayingField f)
    {
        _next.Clear();
        foreach (var (id, material) in Field)
        {
            var units = material.Units;
            units -= Transfer(units, f.DecayE6, material.DecayRemainder, out var decay);
            var export = 0;
            if (f.SpreadE6 != 0 && !_links[id].IsEmpty)
            {
                var moved = Transfer(units, f.SpreadE6, material.ExportRemainder, out export);
                Distribute(_next, _links[id], moved);
                units -= moved;
            }
            if (units > 0)
                _next[id] = new(checked(_next.GetValueOrDefault(id).Units + units), decay, export);
        }
        (Field, _next) = (_next, Field);
    }

    internal static void Distribute(Dictionary<uint, Material> field, ImmutableArray<Link> links, long units)
    {
        if (units == 0) return;
        if (links.Length == 1)
        {
            Add(field, links[0].CellId, units);
            return;
        }
        Span<(Int128 NegativeRemainder, uint Id)> shares = links.Length <= 32
            ? stackalloc (Int128, uint)[links.Length] : new (Int128, uint)[links.Length];
        Int128 weight = 0;
        foreach (var link in links) weight += link.Weight;
        var left = units;
        for (var i = 0; i < links.Length; i++)
        {
            var link = links[i];
            var (amount, fraction) = Int128.DivRem((Int128)units * link.Weight, weight);
            Add(field, link.CellId, (long)amount);
            shares[i] = (-fraction, link.CellId);
            left -= (long)amount;
        }
        if (left == 0) return;
        shares.Sort();
        for (var i = 0; i < left; i++) Add(field, shares[i].Id, 1);
    }

    internal static Climate Strength(DecayingField f, long units) =>
        f.Weighted(f.AtCapacity.Scale(Math.Min(units, f.CapacityUnitsPerCell), f.CapacityUnitsPerCell));

    internal static ThermalDelta ThermalStrength(DecayingField f, long units) =>
        f.EffectsAtCapacity!.At(Math.Min(units, f.CapacityUnitsPerCell) / (double)f.CapacityUnitsPerCell * f.WeightE6 / Climate.One);

    internal void Restore(LayerSnapshot saved, DateOnly start, DateOnly date, EnvironmentMap map)
    {
        if (saved.Emitted < 0 || saved.Removed < 0 || (Rule is not LaggedStock &&
            (saved.Carbon != default || saved.Emitted != 0 || saved.Removed != 0)) ||
            (Rule is not DecayingField && saved.Field.Length != 0) || Rule is TimedForce != (saved.Timing != null))
            throw new InvalidDataException($"Invalid saved layer {Rule.Id}.");
        switch (Rule)
        {
            case TimedForce t:
                var timing = saved.Timing!;
                if (timing.SwingE6 is < -Climate.One or > Climate.One || t.SwingDays == 0 && timing.SwingE6 != 0 || timing.StormDay < 0 ||
                    timing.StormDay > 0 && (!t.HasStorms || timing.StormDays > t.LongestStorm || timing.StormDay > timing.StormDays || _body.Cells.All(c => c.CellId != timing.StormCell)))
                    throw new InvalidDataException($"Invalid saved layer {t.Id}.");
                timing.Stream.Restore(_random!);
                (_swingE6, StormDay, _stormDays, StormCell) = (timing.SwingE6, timing.StormDay, timing.StormDays, timing.StormCell);
                Storm = StormDay > 0 ? Around(StormCell, t.StormRadius) : [];
                Hold(date);
                break;
            case PeriodicCurve c:
                SetPhase(c, date.Year - start.Year);
                Effective = date.Year == start.Year ? start : new(date.Year, 1, 1);
                break;
            case LaggedStock s:
                var ledger = saved.Carbon;
                var first = new DateOnly(date.Year, date.Month, 1);
                if ((Int128)saved.Removed + s.MonthlyUptakeTonnes >= ledger.ClosingTonnes && saved.Removed > 0)
                    throw new InvalidDataException($"Infeasible pending removal {s.Id}.");
                if (first <= start ? ledger != Carbon :
                    ledger.OpeningTonnes <= 0 || ledger.ClosingTonnes <= 0 || ledger.EmittedTonnes < 0 ||
                    ledger.RemovedTonnes < 0 || ledger.UptakeTonnes != s.MonthlyUptakeTonnes ||
                    (Int128)ledger.OpeningTonnes + ledger.EmittedTonnes - ledger.RemovedTonnes - ledger.UptakeTonnes != ledger.ClosingTonnes ||
                    ledger.TargetMC != Interpolate(s.Knots, ledger.ClosingTonnes) ||
                    ledger.Saturated != (ledger.ClosingTonnes < s.Knots[0].X || ledger.ClosingTonnes > s.Knots[^1].X) ||
                    ledger.ResponseMC is < int.MinValue or > int.MaxValue ||
                    ledger.Remainder <= -s.ResponseMonths || ledger.Remainder >= s.ResponseMonths)
                    throw new InvalidDataException($"Invalid carbon ledger {s.Id}.");
                Carbon = ledger;
                Held = s.Weighted(new(ledger.ResponseMC));
                Effective = first > start ? first : start;
                Emitted = saved.Emitted;
                Removed = saved.Removed;
                break;
            case DecayingField f:
                Effective = date;
                Field.Clear();
                foreach (var (id, m) in saved.Field)
                    if (!map.Cells.TryGetValue(id, out var cell) || !f.Includes(cell) || m.Units <= 0 ||
                        m.DecayRemainder is < 0 or >= Climate.One || m.ExportRemainder is < 0 or >= Climate.One ||
                        !Field.TryAdd(id, m))
                        throw new InvalidDataException($"Invalid field {f.Id} cell {id}.");
                break;
        }
    }
}
