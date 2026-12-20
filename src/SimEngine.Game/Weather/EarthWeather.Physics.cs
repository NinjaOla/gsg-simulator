namespace SimEngine.Game.Weather;

public readonly record struct MoistureBudget(int OpeningMm10, int PrevailingMm10, int OnshoreMm10,
    int VentilationMm10, int OverflowMm10, int ClosingMm10, int UpliftMm10,
    int PressureMixMm10, int PressureHpa10, int EastMs10, int NorthMs10);

public sealed partial class EarthWeather
{
    private MoistureBudget[]? _budgets;
    internal void EnableBudgets() => _budgets ??= new MoistureBudget[_regions.Length];
    internal MoistureBudget Budget(int index) => (_budgets ?? throw new InvalidOperationException("Enable moisture tracking first."))[index];
    private int[]? _vapour;
    private int[]? _nextVapour;
    private readonly record struct SeaRoute(int Source, int Neighbor, int Distance);
    private SeaRoute[]? _routes;
    private readonly record struct Flow(int Upstream, int Prevailing, int Maritime);
    private Flow[]? _flows;
    private int[]? _uplift;
    private readonly record struct Crossing(int A, int B, int Block, int CoolingC10);
    private Crossing[] _crossings = [];

    internal static EarthWeather CreatePhysics(BodyMap body, DateOnly start, ulong seed)
    {
        var regions = body.Regions;
        var indices = body.Cells.Select((cell, i) => (cell.CellId, i)).ToDictionary(x => x.CellId, x => x.i);
        var weather = new EarthWeather(regions, start, seed, false)
        {
            _vapour = new int[regions.Length],
            _nextVapour = new int[regions.Length],
            _routes = new SeaRoute[regions.Length],
            _flows = new Flow[regions.Length],
            _uplift = new int[regions.Length],
            _crossings = [.. body.Crossings.Select(e => new Crossing(indices[e.A], indices[e.B], e.BlockPercent,
                WeatherFactors.Round(98 * e.LiftMetres, 1000)))],
        };
        for (var i = 0; i < regions.Length; i++)
        {
            var surface = regions[i].Surface;
            weather._routes[i] = new(i, i, surface == ThermalSurface.Ocean ? 0 : -1);
            var temperature = SolarBalanceC10(regions[i], start);
            var dry = surface == ThermalSurface.Desert;
            weather._today[i] = weather._today[i] with
            {
                TemperatureC10 = temperature,
                SoilMm10 = dry ? 50 : weather._today[i].SoilMm10,
            };
            weather._vapour[i] = CapacityMm10(temperature) * (dry ? 25 : surface == ThermalSurface.Ocean ? 80 : 55) / 100;
        }
        // Build coastward routes in distance bands so cell order cannot shorten the journey.
        var routes = weather._routes;
        for (var distance = 1; distance <= 4; distance++)
        {
            for (var i = 0; i < regions.Length; i++)
            {
                if (routes[i].Distance >= 0 || regions[i].RidgeBlockPercent == 100) continue;
                var neighbor = body.Cells[i].Neighbors
                    .Where(link => routes[indices[link.CellId]].Distance == distance - 1)
                    .OrderByDescending(link => link.Weight).ThenBy(link => link.CellId)
                    .Select(link => indices[link.CellId]).FirstOrDefault(-1);
                if (neighbor >= 0) routes[i] = new(routes[neighbor].Source, neighbor, distance);
            }
        }
        weather.InitializeAirLinks(body, indices);
        return weather;
    }

    private static int AnnualBalanceC10(WeatherRegion region)
    {
        var latitude = region.LatitudeE6 / 100_000;
        return 300 - 8 * latitude * latitude / 10000;
    }

    // Approximate absorbed sunlight and linear outgoing heat loss. No station normals.
    private static int SolarBalanceC10(WeatherRegion region, DateOnly date)
    {
        var latitude = region.LatitudeE6 / 100_000;
        var days = DateTime.IsLeapYear(date.Year) ? 366 : 365;
        var phase = (date.DayOfYear + days - 80) % days * 4000 / days;
        var x = phase % 2000 - 1000;
        var season = (phase < 2000 ? 1 : -1) * (1000 - x * x / 1000);
        var seasonal = 3 * latitude * season / 10000;
        return AnnualBalanceC10(region) + (region.Surface == ThermalSurface.Ocean ? seasonal / 3 : seasonal);
    }

    // Approximate saturation column depth, doubling every 10 C around freezing.
    private static int CapacityMm10(int temperature)
    {
        var t = Math.Clamp(temperature, -500, 400) + 500;
        return (80 << (t / 100)) * (100 + t % 100) / 3200;
    }

    private void PrepareFlow(DateOnly date, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        var flows = _flows!;
        var uplift = _uplift!;
        Array.Clear(uplift);
        DiagnosePressure(date, global, local);
        for (var i = 0; i < _regions.Length; i++)
        {
            var region = _regions[i];
            var factors = local.IsEmpty ? global : local[i];
            var upstream = region.UpwindIndex < 0 ? i : region.UpwindIndex;
            var transmission = 100 - region.RidgeBlockPercent;
            var balance = SolarBalanceC10(region, date) + WeatherFactors.Round(factors.ShiftMC, 100);
            var route = _routes![i];
            // Heating over land draws maritime air across the prevailing wind. Blend rather than flip directions.
            var onshore = route.Distance <= 0 ? 0 : Math.Clamp((balance - _today[route.Source].TemperatureC10) * 3,
                0, 100 - 5 * (route.Distance - 1));
            flows[i] = new(upstream, (100 - onshore) * transmission, onshore * transmission);
        }
        foreach (var edge in _crossings)
        {
            var net = Through(edge.A, edge.B, edge.Block) - Through(edge.B, edge.A, edge.Block);
            if (net == 0 || edge.CoolingC10 == 0) continue;
            var source = net > 0 ? edge.A : edge.B;
            var capacity = CapacityMm10(_today[source].TemperatureC10 - edge.CoolingC10);
            var excess = Math.Max(0, _vapour![source] - capacity);
            // Only the moving fraction ascends. Partial condensation approximates latent heating.
            uplift[source] += WeatherFactors.Round((long)excess * Math.Abs(net), 20000);
        }

        int Through(int from, int to, int block)
        {
            var flow = flows[to];
            var prevailing = flow.Upstream == from;
            var maritime = _routes![to].Neighbor == from;
            var p = prevailing ? flow.Prevailing * (100 - block) / 100 : flow.Prevailing;
            var m = maritime ? flow.Maritime * (100 - block) / 100 : flow.Maritime;
            flows[to] = new(flow.Upstream, p, m);
            var drift = _drift[to];
            var weight = drift.From == from ? drift.Weight * (100 - block) / 100 : 0;
            if (drift.From == from) _drift[to] = drift with { Weight = weight };
            return Math.Min(10000, (prevailing ? p / 5 : 0) + (maritime ? m : 0) + weight);
        }
    }

    private ReadOnlySpan<WeatherDay> StepPhysics(DateOnly date, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        PrepareFlow(date, global, local);
        var vapour = _vapour!;
        var next = _nextVapour!;
        var uplift = _uplift!;
        int CrossingVapour(int source) => Math.Max(0, vapour[source] - uplift[source]);
        for (var i = 0; i < _regions.Length; i++)
        {
            var region = _regions[i];
            var factors = local.IsEmpty ? global : local[i];
            var prior = _today[i];
            var ocean = region.Surface == ThermalSurface.Ocean;
            var (upstream, prevailing, maritime) = _flows![i];
            var route = _routes![i];
            var balance = SolarBalanceC10(region, date) + WeatherFactors.Round(factors.ShiftMC, 100);
            var fromLand = ocean && _regions[upstream].Surface != ThermalSurface.Ocean;
            var mixed = prior.TemperatureC10 + WeatherFactors.Round(
                (_today[upstream].TemperatureC10 - prior.TemperatureC10) * prevailing, fromLand ? 500_000 : 50_000);
            if (maritime > 0) mixed += WeatherFactors.Round((_today[route.Neighbor].TemperatureC10 - mixed) * maritime, 20_000);
            var drift = _drift[i];
            mixed += WeatherFactors.Round((_today[drift.From].TemperatureC10 - mixed) * drift.Weight, 10000);
            var thermalDays = ocean ? 30 : 5;
            var noise = WeatherFactors.Adjust(_local.NextInt32(-6, 7), factors.VariabilityE6);
            var temperature = Math.Clamp(mixed + WeatherFactors.Round(balance - mixed, thermalDays) + noise, -1000, 800);
            var moisture = vapour[i] + WeatherFactors.Round(((upstream == i ? vapour[i] : CrossingVapour(upstream)) - vapour[i]) * prevailing,
                fromLand ? 250_000 : 50_000);
            var afterPrevailing = moisture;
            if (maritime > 0)
                moisture += WeatherFactors.Round((CrossingVapour(route.Neighbor) - moisture) * maritime, 10_000);
            var afterOnshore = moisture;
            moisture += WeatherFactors.Round((CrossingVapour(drift.From) - moisture) * drift.Weight, 10000);
            var forced = Math.Min(moisture, uplift[i]);
            var capacity = CapacityMm10(temperature);
            // Convergence favours condensation; ventilation exports some vapour to the unresolved upper air.
            var lift = maritime / 50;
            var chance = Math.Clamp(((moisture - forced) * 1000 / capacity + lift - 700) * 3000, 0, Climate.One);
            var adjusted = Math.Clamp(chance + factors.ChancePointsE6, 0, Climate.One);
            var roll = _local.NextInt32(0, Climate.One);
            var rain = forced;
            if (roll < adjusted)
                rain += Math.Min(moisture - forced, WeatherFactors.Adjust(
                    Math.Max((moisture - forced) / 5, moisture - forced - capacity), factors.IntensityE6));
            var anomaly = Math.Clamp(temperature - balance, -700, 700);
            var day = ocean
                ? new WeatherDay(temperature, anomaly, temperature > 0 ? rain : 0, temperature <= 0 ? rain : 0,
                    0, 0, 0, WeatherFactors.Adjust(Math.Max(0, 10 + temperature / 10), factors.EvaporationE6), 0, 0, false)
                : SettleWater(prior, temperature, anomaly, rain, false, 50, factors.EvaporationE6);
            // Maritime inflow displaces dry-air ventilation, leaving a 1% daily loss at full strength.
            var retained = region.Surface == ThermalSurface.Desert ? 8000 : ocean ? 10000 : 9600 + 3 * maritime / 100;
            var available = moisture - rain + day.EvaporationMm10;
            var remaining = WeatherFactors.Round(available * retained, 10000);
            next[i] = Math.Min(2000, remaining);
            if (_budgets != null)
                _budgets[i] = new(vapour[i], afterPrevailing - vapour[i], afterOnshore - afterPrevailing,
                    available - remaining, remaining - next[i], next[i], forced, moisture - afterOnshore,
                    _pressure[i], drift.EastMs10, drift.NorthMs10);
            _next[i] = day;
            _observations[i] = new(region.Months[date.Month - 1].TemperatureC10, 0, chance, adjusted, roll);
        }
        (_vapour, _nextVapour) = (next, vapour);
        (_today, _next) = (_next, _today);
        return _today;
    }
}
