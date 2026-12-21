namespace SimEngine.Game.Weather;

public readonly record struct MoistureBudget(int OpeningMm10, int PrevailingMm10, int OnshoreMm10,
    int VentilationMm10, int OverflowMm10, int ClosingMm10, int UpliftMm10,
    int PressureMixMm10, int PressureHpa10, int EastMs10, int NorthMs10);

public sealed partial class EarthWeather
{
    private MoistureBudget[]? _budgets;
    internal void EnableBudgets()
    {
        _budgets ??= new MoistureBudget[_regions.Length];
        _components ??= new (Int128 Prevailing, Int128 Maritime)[_regions.Length];
    }
    internal MoistureBudget Budget(int index) => (_budgets ?? throw new InvalidOperationException("Enable moisture tracking first."))[index];
    private int[]? _vapour;
    private int[] _nextVapour = [];
    private int[] _waterPercent = [];
    private readonly record struct Ground(int SoilMm10, int EvaporationE6, int MarineE6, int RootE6, int LandE6);
    private Ground[] _ground = [];
    private int[] _balance = [];
    private int[] _onshore = [];
    private long[] _area = [];
    private long[] _remainder = [];
    private Transport[] _transport = [];
    private (Int128 Prevailing, Int128 Maritime)[]? _components;
    private Boundary[] _boundaries = [];

    private struct Transport
    {
        public Int128 Net;
        public int Convergence, Uplift, Heat, Inflow;
    }

    private readonly record struct Boundary(int A, int B, long Area, int Prevailing, int Maritime,
        int Mixing, int CoolingFromA, int CoolingFromB)
    {
        // A flux in thousandths of a tenth of a millimetre over the shared area.
        public Int128 Volume(int flux) => Area <= long.MaxValue / 2_000_000
            ? flux * Area / 1000 : (Int128)flux * Area / 1000;
    }

    internal PlanetaryHeat? Heat { get; private init; }

    internal static EarthWeather CreatePhysics(BodyMap body, DateOnly start, ulong seed, bool detailedHeat = false)
    {
        var regions = body.Regions;
        var count = regions.Length;
        var indices = body.Cells.Select((cell, i) => (cell.CellId, i)).ToDictionary(x => x.CellId, x => x.i);
        var planetary = !body.Materials.IsEmpty;
        var weather = new EarthWeather(regions, start, seed, false, planetary)
        {
            _vapour = new int[count],
            _nextVapour = new int[count],
            _area = [.. body.Cells.Select(c => c.AreaM2)],
            _remainder = new long[count],
            _transport = new Transport[count],
            _waterPercent = planetary ? [] : new int[count],
            _ground = planetary ? new Ground[count] : [],
            _balance = new int[count],
            _onshore = new int[count],
            Heat = body.Planet == null ? null : new(body, start, detailedHeat),
        };
        var season = Season(start);
        for (var i = 0; i < count; i++)
        {
            var surface = regions[i].Surface;
            var cell = body.Cells[i];
            if (cell.Physical is { } physical)
            {
                var m = body.Materials[i];
                weather._ground[i] = new(m.SoilCapacityMm * 10, (int)Math.Round(m.EvaporationFactor * physical.LandFractionE6),
                    (int)Math.Round(body.Ocean!.EvaporationFactor * (Climate.One - physical.LandFractionE6)),
                    (int)Math.Round(m.RootAccessFactor * Climate.One), physical.LandFractionE6);
            }
            else
                weather._waterPercent[i] = surface == ThermalSurface.Ocean ? 100 :
                    100 - (int)Climate.Round((Int128)cell.Provinces.Sum(p => p.AreaM2) * 100, cell.AreaM2);
            var temperature = weather.Heat?.AnnualC10(i) ?? weather.SolarBalanceC10(i, season);
            var dry = surface == ThermalSurface.Desert;
            weather._today[i] = weather._today[i] with
            {
                TemperatureC10 = temperature,
                SoilMm10 = dry ? 50 : surface == ThermalSurface.Ocean ? 0 : weather.SoilLimit(i) / 2,
            };
            weather._vapour[i] = CapacityMm10(temperature) * (dry ? 25 : surface == ThermalSurface.Ocean ? 80 : 55) / 100;
        }
        weather.InitializeAirLinks(body, indices);
        weather.InitializeBoundaries(body, indices);
        return weather;
    }

    private void InitializeBoundaries(BodyMap body, Dictionary<uint, int> indices)
    {
        static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);
        var ridges = body.Crossings.ToDictionary(e => Pair(indices[e.A], indices[e.B]));
        var count = _regions.Length;
        var neighbors = new List<int>[count];
        var edges = new HashSet<(int, int)>();
        for (var i = 0; i < count; i++)
        {
            neighbors[i] = [];
            foreach (var link in body.Cells[i].Neighbors) edges.Add(Pair(i, indices[link.CellId]));
            if (_regions[i].UpwindIndex >= 0) edges.Add(Pair(i, _regions[i].UpwindIndex));
        }
        foreach (var (a, b) in edges.Order())
        {
            if (ridges.GetValueOrDefault((a, b))?.BlockPercent == 100 ||
                _regions[a].RidgeBlockPercent == 100 || _regions[b].RidgeBlockPercent == 100) continue;
            neighbors[a].Add(b);
            neighbors[b].Add(a);
        }

        // Distance gives the direction of the sea breeze, not a teleport to a remote ocean.
        var distance = new int[count];
        Array.Fill(distance, -1);
        var queue = new Queue<int>();
        for (var i = 0; i < count; i++)
        {
            if (_regions[i].Surface != ThermalSurface.Ocean) continue;
            distance[i] = 0;
            queue.Enqueue(i);
        }
        while (queue.TryDequeue(out var here))
        {
            foreach (var there in neighbors[here])
            {
                if (distance[there] >= 0) continue;
                distance[there] = distance[here] + 1;
                queue.Enqueue(there);
            }
        }

        // Per-mille outgoing limits: 15% prevailing, 10% maritime, 60% exchange
        // and 10% pressure drift. The return flow prevents draining coastal columns.
        var prevailing = new int[count];
        var maritime = new int[count];
        for (var i = 0; i < count; i++)
        {
            var downwind = 0;
            var inland = 0;
            foreach (var j in neighbors[i])
            {
                if (_regions[j].UpwindIndex == i) downwind++;
                if (distance[j] > distance[i]) inland++;
            }
            prevailing[i] = 150 / Math.Max(1, downwind);
            maritime[i] = inland == 0 ? 0 : 400 / (4 + distance[i]) / inland;
        }
        var boundaries = new List<Boundary>(edges.Count);
        for (var a = 0; a < count; a++)
        {
            foreach (var b in neighbors[a])
            {
                if (b < a) continue;
                var ridge = ridges.GetValueOrDefault((a, b));
                var transmission = (100 - (ridge?.BlockPercent ?? 0)) *
                    (100 - Math.Max(_regions[a].RidgeBlockPercent, _regions[b].RidgeBlockPercent));
                var p = (_regions[b].UpwindIndex == a ? prevailing[a] : 0) -
                    (_regions[a].UpwindIndex == b ? prevailing[b] : 0);
                var m = distance[b] > distance[a] ? maritime[a] : distance[a] > distance[b] ? -maritime[b] : 0;
                var mixing = 600 / Math.Max(neighbors[a].Count, neighbors[b].Count);
                int Cooling(int source) => WeatherFactors.Round(98 * (ridge?.Ascent(body.Cells[source].Physical?.ElevationM ?? 0) ?? 0), 1000);
                boundaries.Add(new(a, b, Math.Min(_area[a], _area[b]), p * transmission / 10000,
                    m * transmission / 10000, mixing * transmission / 10000, Cooling(a), Cooling(b)));
            }
        }
        _boundaries = [.. boundaries];
    }

    private static int SoilCapacity(ThermalSurface surface) => surface == ThermalSurface.Forest ? 3000 : 1500;
    private int SoilLimit(int i) => _ground.Length == 0 ? SoilCapacity(_regions[i].Surface) : _ground[i].SoilMm10;

    private static int AnnualBalanceC10(WeatherRegion region)
    {
        var latitude = region.LatitudeE6 / 100_000;
        return 300 - 8 * latitude * latitude / 10000;
    }

    private static int Season(DateOnly date)
    {
        var days = DateTime.IsLeapYear(date.Year) ? 366 : 365;
        var phase = (date.DayOfYear + days - 80) % days * 4000 / days;
        var x = phase % 2000 - 1000;
        return (phase < 2000 ? 1 : -1) * (1000 - x * x / 1000);
    }

    private int SolarBalanceC10(int i, int season)
    {
        var region = _regions[i];
        var seasonal = 3 * (region.LatitudeE6 / 100_000) * season / 10000;
        if (_ground.Length > 0 && region.Surface == ThermalSurface.Coast)
            return AnnualBalanceC10(region) + seasonal / 3 +
                WeatherFactors.Adjust(seasonal - seasonal / 3, _ground[i].LandE6);
        return AnnualBalanceC10(region) + (region.Surface == ThermalSurface.Ocean ? seasonal / 3 : seasonal);
    }

    private static int CapacityMm10(int temperature)
    {
        var t = Math.Clamp(temperature, -500, 400) + 500;
        return (80 << (t / 100)) * (100 + t % 100) / 3200;
    }

    private void TransportMoisture(int[] vapour)
    {
        Array.Clear(_transport);
        if (_components != null) Array.Clear(_components);
        foreach (ref readonly var edge in _boundaries.AsSpan())
        {
            var a = edge.A;
            var b = edge.B;
            var breeze = (_onshore[a] + _onshore[b]) / 2;
            var m = edge.Maritime * breeze / 100;
            var p = edge.Prevailing * (100 - breeze) / 100;
            var drift = ((_drift[b].From == a ? _drift[b].Weight : 0) -
                (_drift[a].From == b ? _drift[a].Weight : 0)) * edge.Mixing / 30000;
            var wind = p + m + drift;
            ref var left = ref _transport[a];
            ref var right = ref _transport[b];
            left.Convergence -= wind;
            right.Convergence += wind;
            var source = wind >= 0 ? a : b;
            var destination = wind >= 0 ? b : a;
            var strength = Math.Abs(wind);
            if (Heat == null)
            {
                ref var incoming = ref _transport[destination];
                incoming.Inflow += strength;
                incoming.Heat += (_today[source].TemperatureC10 - _today[destination].TemperatureC10) * strength;
            }
            var moving = vapour[source];
            var cooling = wind >= 0 ? edge.CoolingFromA : edge.CoolingFromB;
            if (cooling > 0 && wind != 0)
            {
                var crest = CapacityMm10(_today[source].TemperatureC10 - cooling);
                var condensed = Math.Max(0, moving - crest) / 2;
                var ascent = condensed * strength / 1000;
                if (edge.Area != _area[source]) ascent = (int)((Int128)ascent * edge.Area / _area[source]);
                _transport[source].Uplift += ascent;
                moving -= condensed;
            }
            // Transfer the same volume at both ends. Keep sub-tenth depths even on unequal cells.
            var total = edge.Volume(moving * wind + (vapour[a] - vapour[b]) * edge.Mixing);
            left.Net -= total;
            right.Net += total;
            if (_components == null) continue;
            var prevailing = edge.Volume(moving * p);
            var maritime = edge.Volume(moving * m);
            _components[a].Prevailing -= prevailing;
            _components[b].Prevailing += prevailing;
            _components[a].Maritime -= maritime;
            _components[b].Maritime += maritime;
        }
    }

    private ReadOnlySpan<WeatherDay> StepPhysics(DateOnly date, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        var vapour = _vapour!;
        var next = _nextVapour;
        var season = Heat?.Season(date) ?? Season(date);
        DiagnosePressure(season, global, local);
        TransportMoisture(vapour);
        for (var i = 0; i < _regions.Length; i++)
        {
            var region = _regions[i];
            var factors = local.IsEmpty ? global : local[i];
            var prior = _today[i];
            var ocean = region.Surface == ThermalSurface.Ocean;
            var balance = _balance[i];
            var drift = _drift[i];
            ref readonly var flow = ref _transport[i];
            var temperature = prior.TemperatureC10;
            if (Heat == null)
            {
                var mixed = prior.TemperatureC10 + WeatherFactors.Round(flow.Heat, Math.Max(flow.Inflow, ocean ? 10000 : 1000));
                var noise = WeatherFactors.Adjust(_local.NextInt32(-6, 7), factors.VariabilityE6);
                temperature = Math.Clamp(mixed + WeatherFactors.Round(balance - mixed, ocean ? 30 : 5) + noise, -1000, 800);
            }
            var opening = (Int128)vapour[i] * _area[i] + _remainder[i];
            var volume = opening + flow.Net;
            int moisture;
            if (volume <= long.MaxValue)
                moisture = checked((int)Math.DivRem((long)volume, _area[i], out _remainder[i]));
            else
            {
                var (whole, fraction) = Int128.DivRem(volume, _area[i]);
                _remainder[i] = (long)fraction;
                moisture = checked((int)whole);
            }
            var forced = Math.Min(moisture, flow.Uplift);
            var capacity = CapacityMm10(temperature);
            var humidity = (moisture - forced) * 1000 / capacity;
            var heating = Math.Clamp(temperature - 150, 0, 150);
            var convection = ocean ? 0 : heating + Math.Max(0, temperature - balance);
            var lift = Math.Clamp(flow.Convergence, -100, 200) + convection;
            if (!ocean && region.Surface != ThermalSurface.Desert)
            {
                // Lift from moist summer inflow; cooler continental winter air suppresses convection.
                var departure = Heat == null ? balance - AnnualBalanceC10(region) : temperature - balance;
                lift += 2 * _onshore[i] + Math.Clamp(departure * 3, -200, 100);
            }
            var threshold = region.Surface == ThermalSurface.Desert ? 1400 : 700;
            var chance = Math.Clamp((humidity + lift - threshold) * 3000, 0, Climate.One);
            var adjusted = Math.Clamp(chance + factors.ChancePointsE6, 0, Climate.One);
            var roll = _local.NextInt32(0, Climate.One);
            var rain = forced;
            if (roll < adjusted)
                rain += Math.Min(moisture - forced, WeatherFactors.Adjust(
                    Math.Max((moisture - forced) / 5, moisture - forced - capacity), factors.IntensityE6));
            var potential = WeatherFactors.Adjust(Math.Max(0, 10 + temperature / 10), factors.EvaporationE6);
            var day = SettleSurface(i, temperature, balance, moisture, rain, potential, factors.ShiftMC);
            next[i] = moisture - day.RainMm10 - day.SnowfallMm10 + day.EvaporationMm10;
            if (_budgets != null)
            {
                var (prevailing, maritime) = _components![i];
                var afterPrevailing = (int)((opening + prevailing) / _area[i]);
                var afterOnshore = (int)((opening + prevailing + maritime) / _area[i]);
                _budgets[i] = new(vapour[i], afterPrevailing - vapour[i], afterOnshore - afterPrevailing,
                    0, 0, next[i], forced, moisture - afterOnshore,
                    Heat?.SurfacePressureHpa10(i, _pressure[i]) ?? _pressure[i], drift.EastMs10, drift.NorthMs10);
            }
            _next[i] = day;
            _observations[i] = new(region.Months.IsEmpty ? null : region.Months[date.Month - 1].TemperatureC10,
                0, chance, adjusted, roll);
        }
        (_vapour, _nextVapour) = (next, vapour);
        (_today, _next) = (_next, _today);
        return _today;
    }

    private WeatherDay SettleSurface(int i, int temperature, int balance, int moisture, int rain, int potential, int shiftMC)
    {
        var region = _regions[i];
        var prior = _today[i];
        var ocean = region.Surface == ThermalSurface.Ocean;
        var roots = ocean ? 0 : Math.Min(100, 25 + prior.SoilMm10 * 300 / SoilLimit(i));
        int marine, land;
        if (_ground.Length > 0)
        {
            var ground = _ground[i];
            roots = WeatherFactors.Adjust(roots, ground.RootE6);
            if (Heat != null)
                return Heat.Settle(i, prior, rain, moisture, potential, shiftMC, ground.SoilMm10, roots, balance);
            marine = WeatherFactors.Adjust(potential, ground.MarineE6);
            land = WeatherFactors.Adjust(potential, ground.EvaporationE6);
        }
        else
        {
            marine = potential * 3 * _waterPercent[i] / 200;
            var vegetation = region.Surface == ThermalSurface.Forest ? 140 : 85;
            land = potential * (100 - _waterPercent[i]) * vegetation / 10000;
        }
        var sunlight = Math.Clamp(100 + balance - AnnualBalanceC10(region), 40, 125);
        land = land * roots * sunlight / 10000;
        rain = Math.Max(rain, moisture + marine + land - 2000);
        var anomaly = Math.Clamp(temperature - balance, -700, 700);
        if (ocean)
            return new(temperature, anomaly, temperature > 0 ? rain : 0, temperature <= 0 ? rain : 0,
                0, 0, 0, marine, 0, 0, false);
        var day = SettleWater(prior, temperature, anomaly, rain, false, 50,
            soilCapacity: SoilLimit(i), potentialEvaporation: land);
        return day with { EvaporationMm10 = day.EvaporationMm10 + marine };
    }
}
