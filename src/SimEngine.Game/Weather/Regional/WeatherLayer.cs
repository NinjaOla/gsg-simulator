using System.Collections.Immutable;
using System.Text.Json.Serialization;
using WeatherSim.Geography;

namespace SimEngine.Game.Weather;

/// <summary>
/// One entry of <c>climate/regional/layers.json</c>: something that pushes the weather away from its averages, such as an ice age,
/// a monsoon or hurricanes. It says where, when and with what force. Forces of several layers add up.
/// </summary>
/// <param name="Areas">Outlines of [latitude, longitude]. Without any the layer is global.</param>
/// <param name="FadeKm">The force fades away over this distance outside the outlines.</param>
/// <param name="When">Always, if left out.</param>
internal sealed record WeatherLayer(LayerForce Force, float[][][]? Areas = null, double FadeKm = 0, LayerTiming? When = null)
{
    private const decimal MostTonnes = 1e17m;

    /// <summary>The field with a mistake and what it must be, or null.</summary>
    internal (string Field, string Problem)? Invalid()
    {
        static bool Shares(decimal[]? values) => values == null || values.Length == 12 && values.All(v => v is >= 0 and <= 1);
        var f = Force;
        var w = When ?? new();
        if (Areas != null && (Areas.Length == 0 || Areas.Any(a => a is not { Length: >= 3 } || a.Any(p => p is not [>= -90 and <= 90, >= -180 and <= 180]))))
            return ("areas", "must be outlines of 3 or more points [latitude, longitude].");
        if (FadeKm is not (>= 0 and <= 5_000) || FadeKm > 0 && Areas == null) return ("fadeKm", "must be 0 to 5000, and needs areas.");
        if (f.TemperatureC is < -30 or > 30) return ("force.temperatureC", "must be -30 to 30.");
        if (f.RainChance is < -1 or > 1) return ("force.rainChance", "must be -1 to 1.");
        if (f.RainAmount is < -1 or > 3) return ("force.rainAmount", "must be -1 to 3.");
        if (f.Evaporation is < -1 or > 2) return ("force.evaporation", "must be -1 to 2.");
        if (f.Variation is < -1 or > 2) return ("force.variation", "must be -1 to 2.");
        if (f.StormChance is < -1 or > 100) return ("force.stormChance", "must be -1 to 100.");
        if (f.StormRainMm is < 0 or > 1_000) return ("force.stormRainMm", "must be 0 to 1000.");
        if (f == new LayerForce()) return ("force", "must not be empty.");
        if (new object?[] { w.Months, w.CycleYears, w.SwingDays, w.ChancePerMonth, w.Co2, w.Deposit }.Count(v => v != null) > 1)
            return ("when", "must have only one of months, cycleYears, swingDays, chancePerMonth, co2 and deposit.");
        if (!Shares(w.Months)) return ("when.months", "must be 12 values from 0 to 1.");
        if (w.CycleYears is < 1 or > 1_000_000) return ("when.cycleYears", "must be 1 to 1000000.");
        if (w.CycleYears == null != (w.Curve == null) || w.Curve != null && !(w.Curve.Length is >= 3 and <= 1_000 && w.Curve.All(v => v is >= -1 and <= 1) && w.Curve[0] == w.Curve[^1]))
            return ("when.curve", "goes with cycleYears: 3 or more values from -1 to 1, evenly spread over the cycle, with the last like the first.");
        if (w.StartYear != 0 && !(w.StartYear > 0 && w.StartYear < w.CycleYears)) return ("when.startYear", "must be a year within cycleYears.");
        if (w.SwingDays is < 1 or > 3_650) return ("when.swingDays", "must be 1 to 3650.");
        if (!Shares(w.ChancePerMonth)) return ("when.chancePerMonth", "must be 12 values from 0 to 1.");
        if (w.ChancePerMonth == null != (w.Days == null) || w.Days != null && !(w.Days is [>= 1, <= 60] && w.Days[0] <= w.Days[1]))
            return ("when.days", "goes with chancePerMonth: the shortest and the longest time, 1 to 60 days.");
        if (w.ChancePerMonth == null != (w.RadiusKm == null) || w.RadiusKm is not (null or >= 50 and <= 5_000)) return ("when.radiusKm", "goes with chancePerMonth, and must be 50 to 5000.");
        if (w.Co2 is { } c)
        {
            if (c.NormalTonnes is not (>= 1_000 and <= MostTonnes) || c.StartTonnes is not (>= 1_000 and <= MostTonnes)) return ("when.co2", "needs normalTonnes and startTonnes from 1000 to 1e17.");
            if (c.UptakePerMonth < 0 || c.UptakePerMonth >= c.StartTonnes || c.ResponseMonths is < 1 or > 12_000)
                return ("when.co2", "needs uptakePerMonth below startTonnes, and responseMonths from 1 to 12000.");
            if (f != new LayerForce { TemperatureC = f.TemperatureC }) return ("force", "of co2 can only be temperatureC, for twice the normal amount.");
        }
        if (w.Deposit is { } d && (d.Full is < 1 or > 1_000_000_000_000 || d.FadePerDay is < 0 or > 1 || d.SpreadPerDay is < 0 or > 1))
            return ("when.deposit", "needs full from 1 to 1e12, and fadePerDay and spreadPerDay from 0 to 1.");
        if (w.Fed && FadeKm > 0) return ("fadeKm", "cannot be combined with co2 or deposit.");
        return null;
    }

    /// <summary>The layer on the cells of one weather grid.</summary>
    internal EnvironmentLayer Place(string name, ImmutableArray<ClimateCell> cells, int radiusKm, string file)
    {
        var body = cells[0].BodyId;
        ImmutableArray<uint>? ids = null;
        ImmutableArray<int>? strengths = null;
        if (Areas != null)
        {
            var found = cells.Select(c => (c.CellId, Strength: Strength(c, radiusKm))).Where(c => c.Strength > 0).OrderBy(c => c.CellId).ToArray();
            if (found.Length == 0) throw new InvalidDataException($"{file}: the areas of {name} hold no cell of the weather grid. Points are [latitude, longitude].");
            ids = [.. found.Select(c => c.CellId)];
            if (found.Any(c => c.Strength != Climate.One)) strengths = [.. found.Select(c => c.Strength)];
        }
        var w = When ?? new();
        var force = Force.ToClimate();
        if (w.Co2 is { } co2)
        {
            var normal = (long)co2.NormalTonnes;
            // Every doubling adds the same warmth. Points at each half doubling, from a quarter to 32 times the normal amount.
            return new LaggedStock
            {
                Id = name, LabelKey = name, Version = 1, BodyId = body, Cadence = "monthly", CellIds = ids, RegionalOnly = true,
                ReferenceTonnes = normal, InitialTonnes = (long)co2.StartTonnes, InitialResponseMC = (int)Math.Clamp(Math.Round(force.MeanTemperatureMC * Math.Log2((double)(co2.StartTonnes / normal))), -60_000, 60_000),
                ResponseMonths = co2.ResponseMonths, MonthlyUptakeTonnes = (long)co2.UptakePerMonth,
                Knots = [.. Enumerable.Range(-4, 15).Select(k => new Knot(k % 2 == 0 ? Doubled(normal, k / 2) : (long)(normal * Math.Pow(2, k / 2.0)), (int)(force.MeanTemperatureMC * k / 2)))],
            };
        }
        if (w.Deposit is { } deposit)
            return new DecayingField
            {
                Id = name, LabelKey = name, Version = 1, BodyId = body, Cadence = "daily", CellIds = ids, RegionalOnly = true,
                CapacityUnitsPerCell = deposit.Full, DecayE6 = LayerForce.E6(deposit.FadePerDay), SpreadE6 = LayerForce.E6(deposit.SpreadPerDay), AtCapacity = force,
            };
        return new TimedForce
        {
            Id = name, LabelKey = name, Version = 1, BodyId = body, Cadence = "daily", CellIds = ids, StrengthsE6 = strengths, RegionalOnly = true, Force = force,
            MonthsE6 = All(w.Months), CycleYears = w.CycleYears ?? 0, CurveE6 = All(w.Curve), StartYear = w.StartYear, SwingDays = w.SwingDays ?? 0,
            ChancePerMonthE6 = All(w.ChancePerMonth), ShortestStorm = w.Days?[0] ?? 0, LongestStorm = w.Days?[1] ?? 0,
            StormRadius = w.RadiusKm / radiusKm ?? 0,
        };
        static ImmutableArray<int> All(decimal[]? values) => [.. (values ?? []).Select(LayerForce.E6)];
        static long Doubled(long value, int times) => times < 0 ? value >> -times : value << times;
    }

    /// <summary>What the game reports to the layer.</summary>
    internal IEnumerable<InputBinding> Inputs(string name) => When switch
    {
        { Co2.From: { } from } => [new(from, "co2.emittedTonnes", "province", name), new(from, "co2.removedTonnes", "province", name)],
        { Deposit.From: { } from } => [new(from, "corruption.depositedUnits", "province", name)],
        _ => [],
    };

    private int Strength(ClimateCell cell, int radiusKm)
    {
        float lat = cell.LatitudeE6 / 1e6f, lon = cell.LongitudeE6 / 1e6f;
        var strongest = 0;
        foreach (var area in Areas!)
        {
            if (Outline.Contains([.. area.Select(p => (p[0], p[1]))], lat, lon)) return Climate.One;
            if (FadeKm > 0) strongest = Math.Max(strongest, (int)Math.Round(Climate.One * (1 - EdgeKm(area) / FadeKm)));
        }
        return strongest;

        // Flat around the cell, which is close enough for a soft edge.
        double EdgeKm(float[][] area)
        {
            var kmPerDegree = radiusKm * Math.PI / 180;
            var narrow = Math.Cos(lat * Math.PI / 180);
            var nearest = double.MaxValue;
            for (int a = 0, b = area.Length - 1; a < area.Length; b = a++)
            {
                double y = area[a][0] - lat, x = Math.IEEERemainder(area[a][1] - lon, 360) * narrow;
                double dy = area[b][0] - area[a][0], dx = (area[b][1] - area[a][1]) * narrow, length = dx * dx + dy * dy;
                var t = length == 0 ? 0 : Math.Clamp(-(x * dx + y * dy) / length, 0, 1);
                nearest = Math.Min(nearest, Math.Sqrt((x + t * dx) * (x + t * dx) + (y + t * dy) * (y + t * dy)));
            }
            return nearest * kmPerDegree;
        }
    }
}

/// <summary>What a layer does at full strength. Shares are compared with the usual weather: 0.2 is a fifth more.</summary>
/// <param name="RainChance">More or fewer wet days. Counts most where about every other day is wet. A dry season stays dry.</param>
/// <param name="RainAmount">Rain on a wet day.</param>
/// <param name="Variation">Swings of the temperature from day to day.</param>
/// <param name="StormRainMm">Cells have a storm, with at least this much rain a day.</param>
/// <param name="StormChance">Storms of the other layers here.</param>
internal sealed record LayerForce(decimal TemperatureC = 0, decimal RainChance = 0, decimal RainAmount = 0, decimal Evaporation = 0,
    decimal Variation = 0, decimal StormRainMm = 0, decimal StormChance = 0)
{
    internal static int E6(decimal share) => (int)Math.Round(share * Climate.One, MidpointRounding.AwayFromZero);

    internal Climate ToClimate() => new((long)Math.Round(TemperatureC * 1_000), 0, E6(RainAmount), E6(Variation), E6(Evaporation), E6(StormChance),
        E6(RainChance), ClimateZone.Tenths(StormRainMm));
}

/// <summary>When a layer acts. At most one kind; without any it is always at full strength.</summary>
/// <param name="Months">Strength in each twelfth of the year, 0 to 1.</param>
/// <param name="CycleYears">A cycle that repeats, with the strength in <paramref name="Curve"/>.</param>
/// <param name="StartYear">Year of the cycle in which a game starts.</param>
/// <param name="SwingDays">Strength drifts at random between -1 and 1, and takes about this long to change.</param>
/// <param name="ChancePerMonth">Storms, one at a time, with a centre anywhere in the areas.</param>
/// <param name="Days">The shortest and the longest storm.</param>
/// <param name="RadiusKm">Size of a storm.</param>
internal sealed record LayerTiming(decimal[]? Months = null, int? CycleYears = null, decimal[]? Curve = null, int StartYear = 0, int? SwingDays = null,
    decimal[]? ChancePerMonth = null, int[]? Days = null, double? RadiusKm = null, Co2Timing? Co2 = null, DepositTiming? Deposit = null)
{
    [JsonIgnore] internal bool Fed => Co2 != null || Deposit != null;
}

/// <summary>A gas in the air. Each doubling of the normal amount adds the force once more, slowly.</summary>
/// <param name="From">Who in the game emits and removes it.</param>
internal sealed record Co2Timing(decimal NormalTonnes, decimal StartTonnes, decimal UptakePerMonth = 0, int ResponseMonths = 120, string? From = null);

/// <summary>Something lying on the ground or hanging in the air, such as ash. A cell with the full amount feels the full force.</summary>
internal sealed record DepositTiming(long Full, decimal FadePerDay, decimal SpreadPerDay = 0, string? From = null);

/// <summary>A <see cref="WeatherLayer"/> on a weather grid, unless something feeds it.</summary>
public sealed record TimedForce : EnvironmentLayer
{
    public required Climate Force { get; init; }
    /// <summary>For each of the cell IDs. Null is full strength everywhere.</summary>
    public ImmutableArray<int>? StrengthsE6 { get; init; }
    public ImmutableArray<int> MonthsE6 { get; init; } = [];
    public int CycleYears { get; init; }
    public ImmutableArray<int> CurveE6 { get; init; } = [];
    public int StartYear { get; init; }
    public int SwingDays { get; init; }
    public ImmutableArray<int> ChancePerMonthE6 { get; init; } = [];
    public int ShortestStorm { get; init; }
    public int LongestStorm { get; init; }
    /// <summary>In radians, seen from the centre of the planet.</summary>
    public double StormRadius { get; init; }
    [JsonIgnore] internal bool HasStorms => !ChancePerMonthE6.IsEmpty;

    internal bool IsValid() => (StrengthsE6 is not { } s || CellIds is { } ids && s.Length == ids.Length && s.All(v => v is > 0 and <= Climate.One)) &&
        !MonthsE6.IsDefault && MonthsE6.Length is 0 or 12 && !CurveE6.IsDefault && CycleYears >= 0 && (CycleYears == 0 ? CurveE6.IsEmpty : CurveE6.Length >= 2) &&
        SwingDays >= 0 && !ChancePerMonthE6.IsDefault && (ChancePerMonthE6.IsEmpty || ChancePerMonthE6.Length == 12 && ShortestStorm >= 1 && LongestStorm >= ShortestStorm && StormRadius > 0);
}
