#:project ../src/SimEngine.Server/SimEngine.Server.csproj
#:property PublishAot=false

using System.Collections.Immutable;
using System.Diagnostics;
using SimEngine;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Weather;
using SimEngine.Server;

// Run with dotnet run -c Release --file tools/EnvironmentBench.cs
var start = new DateOnly(2023, 12, 28);
var normal = EarthExamples.Regions[1];
var stock = new LaggedStock
{
    Id = "stock", LabelKey = "environment.carbon", BodyId = 0, Version = 1, Cadence = "monthly",
    InitialTonnes = 2000, ReferenceTonnes = 1000, MonthlyUptakeTonnes = 0, InitialResponseMC = 800,
    ResponseMonths = 120, Knots = [new(1000, 0), new(2000, 3000)],
};
var curve = new PeriodicCurve
{
    Id = "cycle", LabelKey = "environment.glacial", BodyId = 0, Version = 1, Cadence = "yearly",
    InitialPhaseYears = 60, ReferencePhaseYears = 0, PeriodYears = 100, Knots = [new(0, 0), new(80, -6000), new(100, 0)],
};
Console.WriteLine("cells,layers,ordinary_us_p50/p95,monthly_us_p50/p95,yearly_us_p50/p95,bytes/day,save_bytes,weather_wire_bytes");
foreach (var size in new[] { 12750, 51000 })
{
    ImmutableArray<ClimateCell> cells = [.. Enumerable.Range(0, size).Select(i => new ClimateCell(
        (uint)i, 0, "test", 1, "station", normal.LatitudeE6, normal.LongitudeE6, normal.Surface,
        [new(1, 1)], [new((uint)(i ^ 1), 1)]))];
    foreach (var coverage in new[] { -1, 0, 1, 100 })
    {
        ImmutableArray<EnvironmentLayer> layers = coverage < 0 ? [] : [curve, stock];
        if (coverage > 0)
            layers = layers.Add(new DecayingField
            {
                Id = "local", LabelKey = "environment.residue", BodyId = 0, Version = 1, Cadence = "daily",
                CapacityUnitsPerCell = 1_000_000, DecayE6 = 10_000, SpreadE6 = 200_000,
                AtCapacity = new(-8000, -100000, 500000, 800000),
                Initial = [.. Enumerable.Range(0, size * coverage / 100).Select(i => new Deposit((uint)i, 400000))],
            });
        var map = new EnvironmentMap(new EnvironmentProfile(1, "test", [new("station", normal.Months)], cells, layers, [])
            { Stations = [0, 1, 2, 3] });
        List<double> ordinary = [], month = [], year = [];
        long bytes = 0;
        for (var trial = -3; trial < 20; trial++)
        {
            var model = new EnvironmentModel(map, start, 42);
            for (var i = 1; i <= 36; i++)
            {
                var date = start.AddDays(i);
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var timestamp = Stopwatch.GetTimestamp();
                model.AdvanceTo(date);
                var elapsed = Stopwatch.GetElapsedTime(timestamp).TotalMicroseconds;
                if (trial < 0 || i <= 2) continue;
                bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                (date.DayOfYear == 1 ? year : date.Day == 1 ? month : ordinary).Add(elapsed);
            }
        }
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Seed = 42, StateSectionCodecs = [new EnvironmentCodec(map)],
        }, [new EnvironmentSystem(map)]);
        using var stream = new MemoryStream();
        engine.Save(stream);
        var summary = WeatherProjection.Project(EnvironmentState.For(engine.State));
        static int Length(WeatherSummary? weather) => WireCodec.Encode(
            new ServerMessages.StreamUpdatePush(new SessionStreamUpdate { Weather = weather })).Length;
        static string Stats(List<double> samples)
        {
            samples.Sort();
            return $"{samples[(samples.Count - 1) / 2]:F0}/{samples[(int)Math.Ceiling(0.95 * samples.Count) - 1]:F0}";
        }
        Console.WriteLine($"{size},{(coverage < 0 ? "none" : $"{coverage}%")},{Stats(ordinary)},{Stats(month)},{Stats(year)}," +
            $"{bytes / (ordinary.Count + month.Count + year.Count)},{stream.Length},{Length(summary) - Length(null)}");
    }
}
