using System.Collections.Immutable;
using System.Text.Json.Serialization;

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

    internal LayerState(EnvironmentLayer rule, BodyMap body, DateOnly start)
    {
        Rule = rule;
        Effective = start;
        switch (rule)
        {
            case PeriodicCurve c:
                SetPhase(c, 0);
                break;
            case LaggedStock s:
                SetCarbon(s, s.InitialTonnes, s.InitialResponseMC, 0, opening: true);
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
            (Rule is not DecayingField && saved.Field.Length != 0))
            throw new InvalidDataException($"Invalid saved layer {Rule.Id}.");
        switch (Rule)
        {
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
