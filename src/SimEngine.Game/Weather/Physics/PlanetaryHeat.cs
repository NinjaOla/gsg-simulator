using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SimEngine.Game.Weather;

/// <summary>Cell-area means. Positive exchange heats air; positive latent heats the column.</summary>
[method: JsonConstructor]
public readonly record struct HeatBudget(double OpeningJm2, double ClosingJm2, double IncidentWm2,
    double AbsorbedWm2, double OutgoingWm2, double SurfaceSourceWm2, double AirSourceWm2,
    double ExchangeWm2, double EvaporationJm2, double CondensationJm2, double MeltJm2, double FreezingJm2,
    double Albedo, double Transmission, double CapacityJm2K, double EvaporationFactor, bool Saturated)
{
    [JsonIgnore] public double LatentJm2 => CondensationJm2 + FreezingJm2 - EvaporationJm2 - MeltJm2;
    // The rest of the incident shortwave is rejected before it reaches the surface.
    [JsonIgnore] public double SurfaceReflectedWm2 => IncidentWm2 * PlanetaryHeat.ClearSky * Transmission - AbsorbedWm2;
    public double TransportJm2 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double OceanTransportJm2 { get; init; }
    [JsonIgnore] public double ResidualJm2 => ClosingJm2 - OpeningJm2 - LatentJm2 - TransportJm2 - OceanTransportJm2 -
        (AbsorbedWm2 - OutgoingWm2 + SurfaceSourceWm2 + AirSourceWm2) * 86400;
}

public readonly record struct SurfaceWaterBudget(long OpeningLandMm10, int LandPrecipitationMm10, int LandEvaporationMm10,
    int RunoffMm10, long ClosingLandMm10, int MarinePrecipitationMm10, int MarineEvaporationMm10)
{
    [JsonIgnore] public long LandResidualMm10 => OpeningLandMm10 + LandPrecipitationMm10 - LandEvaporationMm10 - RunoffMm10 - ClosingLandMm10;
    [JsonIgnore] public int MarineNetMm10 => MarinePrecipitationMm10 - MarineEvaporationMm10;
}

public readonly record struct AirReading(int EastMs10, int NorthMs10, int PressureHpa10, int UpliftMm10);
public readonly record struct CrossingFlow(int FromAToBPermille, int UpliftMm10);
public readonly record struct ThermalReading(int SurfaceC10, int? LandC10, int? WaterC10, HeatBudget? Budget)
{
    public AirReading Air { get; init; }
    public SurfaceWaterBudget Water { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeaIce? Ice { get; init; }
}

// Tile stores are J per m2 of that tile relative to freezing. Air covers the whole cell.
[method: JsonConstructor]
internal readonly record struct HeatStores(double Land, double Water, double Air, int LandC10, int WaterC10);
internal sealed record HeatSnapshot(HeatStores[] Stores, HeatBudget[] Reports, AirReading[] Air,
    SurfaceWaterBudget[] Water, CrossingFlow[] Crossings)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OceanDiagnostics? Ocean { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeaIce[]? Ice { get; init; }
}

internal sealed class PlanetaryHeat
{
    private const double Seconds = 86400;
    private const double Freezing = 273.15;
    private const double Vaporization = 250_000; // J/m2 per 0.1 mm
    private const double Fusion = 33_400;
    private const double Conductance = 18 * Seconds;
    private const double Sigma = 5.670374419e-8;
    internal const double ClearSky = 0.82;
    private const double AirAbsorption = 0.18;
    private const double AirEmission = 0.55;

    private readonly record struct Tile(double Capacity, double InverseCapacity, double Albedo, double Transmission, double Heat,
        double AirHeat, double Evaporation, double Coupling, bool Saturated);

    private struct Column
    {
        internal double Land, Lapse, InverseAirCapacity, ExchangeResponse;
        internal int Report;
        internal Tile Ground;
    }

    private readonly BodyMap _body;
    private readonly PlanetSettings _planet;
    private readonly DateOnly _epoch;
    private readonly double _emission;
    private readonly Column[] _columns;
    private readonly HeatStores[] _stores;
    private readonly AirReading[] _air;
    private readonly SurfaceWaterBudget[] _water;
    internal readonly CrossingFlow[] Crossings;
    private readonly SolarLatitude[] _latitudes;
    private readonly double[] _sun;
    private readonly ThermalDelta[] _effects;
    private readonly ThermalDelta[] _applied;
    private readonly Tile[] _ocean;
    private readonly HeatBudget[] _reports;
    private readonly int[] _annual;
    private OceanTransport? _circulation;
    private SeaIce[]? _ice;
    private bool _partialCover;
    internal OceanDiagnostics? Diagnostics { get; private set; }
    internal void EnableCirculation() => _circulation = new(_body);

    internal void EnableSeaIce(bool partialCover)
    {
        _partialCover = partialCover;
        _ice = new SeaIce[_stores.Length];
        // Start with liquid, not an ice thickness inferred from a supercooled slab.
        double minimum = SeaIce.InterfaceC * _ocean[0].Capacity;
        for (int i = 0; i < _stores.Length; i++)
            if (_stores[i].Water < minimum)
                _stores[i] = _stores[i] with { Water = minimum, WaterC10 = Tenths(SeaIce.InterfaceC) };
    }

    internal PlanetaryHeat(BodyMap body, DateOnly epoch, bool detailed)
    {
        _body = body;
        _epoch = epoch;
        _planet = body.Planet!;
        _emission = Sigma * (1 - _planet.Greenhouse);
        _columns = new Column[body.Cells.Length];
        _stores = new HeatStores[_columns.Length];
        _air = new AirReading[_columns.Length];
        _water = new SurfaceWaterBudget[_columns.Length];
        Crossings = new CrossingFlow[body.Crossings.Length];
        _effects = body.Layers.Any(l => l is DecayingField { EffectsAtCapacity: not null }) ?
            new ThermalDelta[_columns.Length] : [];
        _applied = new ThermalDelta[_effects.Length];
        _ocean = new Tile[Math.Max(1, _effects.Length)];
        var ocean = Resolve(body.Ocean!, default);
        Array.Fill(_ocean, ocean);
        _reports = new HeatBudget[detailed ? _columns.Length : body.Stations.Length];
        _latitudes = new SolarLatitude[_columns.Length / body.Columns];
        _sun = new double[_latitudes.Length];
        _annual = new int[_columns.Length];
        for (var row = 0; row < _latitudes.Length; row++)
        {
            var latitude = SolarLatitude.At(body.Cells[row * body.Columns].LatitudeE6 / 1e6);
            _latitudes[row] = latitude;
            double mean = 0;
            for (var month = 0; month < 12; month++)
            {
                var tilt = _planet.AxialTilt * Math.PI / 180 * Math.Sin(Math.Tau * month / 12);
                mean += latitude.DailyMean(Math.Sin(tilt), Math.Cos(tilt)) / 12;
            }
            // A neutral, geography-independent starting column, not a monthly climatology.
            var initial = Math.Sqrt(Math.Sqrt((0.85 * mean + 0.15 / 4) * _planet.SolarIrradiance * 0.7 / _emission)) - Freezing;
            for (var i = row * body.Columns; i < (row + 1) * body.Columns; i++)
            {
                var cell = body.Cells[i];
                var surface = cell.Physical!;
                ref var c = ref _columns[i];
                c.Land = surface.LandFractionE6 / 1e6;
                c.Lapse = surface.ElevationM * 0.0065;
                var airCapacity = 10_000_000 * (_planet.ReferencePressureHpa / 1013.25)
                    * Math.Exp(-surface.ElevationM * c.Land / 8400);
                c.InverseAirCapacity = 1 / airCapacity;
                c.Report = detailed ? i : body.Stations.BinarySearch(cell.CellId);
                c.Ground = Resolve(body.Materials[i], default);
                c.ExchangeResponse = 1 / (airCapacity + c.Land * c.Ground.Coupling + (1 - c.Land) * ocean.Coupling);
                var land = c.Land > 0 ? initial - c.Lapse : 0;
                var water = c.Land < 1 ? initial : 0;
                var air = initial - c.Lapse * c.Land;
                _annual[i] = Tenths(air);
                _stores[i] = new(land * c.Ground.Capacity, water * ocean.Capacity, air * airCapacity,
                    Tenths(land), Tenths(water));
            }
        }
    }

    private static Tile Resolve(SurfaceMaterial material, ThermalDelta layer)
    {
        var d = (material.Effects?.At(1) ?? default) + layer;
        var saturated = false;
        double Bound(double value, double min, double max)
        {
            var bounded = Math.Clamp(value, min, max);
            saturated |= bounded != value;
            return bounded;
        }
        var capacity = material.HeatCapacityJm2K * Bound(1 + d.Capacity, 0.5, 2);
        return new(capacity, 1 / capacity, Bound(material.Albedo + d.Albedo, 0, 1), Bound(1 + d.Transmission, 0, 1),
            Bound(d.SurfaceWm2, -500, 500), Bound(d.AirWm2, -500, 500),
            Bound(material.EvaporationFactor * (1 + d.Evaporation), 0, 3),
            Conductance * capacity / (Conductance + capacity), saturated);
    }

    internal void Begin(DateOnly date)
    {
        Array.Clear(_effects);
        var (sin, cos) = Math.SinCos(_planet.Declination(date, _epoch));
        for (var row = 0; row < _sun.Length; row++)
            _sun[row] = _planet.SolarIrradiance * _latitudes[row].DailyMean(sin, cos);
    }

    internal void Add(int i, ThermalDelta delta) => _effects[i] += delta;
    internal int AnnualC10(int i) => _annual[i];
    internal int ReferencePressureHpa10 => Tenths(_planet.ReferencePressureHpa);
    internal int SurfacePressureHpa10(int i, int reducedPressure) =>
        reducedPressure - ReferencePressureHpa10 + Tenths(1013.25 / (_columns[i].InverseAirCapacity * 10_000_000));
    internal int Season(DateOnly date) => (int)Math.Round(1000 * _planet.Declination(date, _epoch) / (23.44 * Math.PI / 180));
    private static int Tenths(double celsius) => checked((int)Math.Round(celsius * 10));

    private double Outgoing(double temperature)
    {
        var kelvin = Math.Max(0, temperature + Freezing);
        var square = kelvin * kelvin;
        return _emission * square * square;
    }

    private void Refresh(int i)
    {
        ref var c = ref _columns[i];
        if (_applied[i] != _effects[i])
        {
            _applied[i] = _effects[i];
            c.Ground = Resolve(_body.Materials[i], _effects[i]);
            _ocean[i] = Resolve(_body.Ocean!, _effects[i]);
            c.ExchangeResponse = 1 / (1 / c.InverseAirCapacity + c.Land * c.Ground.Coupling + (1 - c.Land) * _ocean[i].Coupling);
        }
    }

    // Equal return mass at the receiving temperature. Compare at a common altitude.
    internal double ReducedAirC(int i) => _stores[i].Air * _columns[i].InverseAirCapacity + _columns[i].Land * _columns[i].Lapse;
    internal double InverseAirCapacity(int i) => _columns[i].InverseAirCapacity;
    internal int TransportedAirC10(int i, double reduced) => Tenths(reduced - _columns[i].Land * _columns[i].Lapse);
    internal bool MultiPass { get; set; }

    internal double ExchangeJm2(int a, int b, int perMille)
    {
        double capacity = 1 / Math.Max(_columns[a].InverseAirCapacity, _columns[b].InverseAirCapacity);
        return (ReducedAirC(a) - ReducedAirC(b)) * capacity * perMille / 1000;
    }

    internal double DirectionalExchangeJm2(int a, int b, int wind, int mixing, double background)
    {
        double left = ReducedAirC(a), right = ReducedAirC(b);
        // Transport the donor's departure from the regional return flow. Keep the
        // return temperature between endpoints so transport cannot create extrema.
        double returning = Math.Clamp(background, Math.Min(left, right), Math.Max(left, right));
        double advected = wind * ((wind > 0 ? left : right) - returning);
        double capacity = 1 / Math.Max(_columns[a].InverseAirCapacity, _columns[b].InverseAirCapacity);
        return (advected + mixing * (left - right)) * capacity / 1000;
    }

    // Each tile reads only the opening column. Neighbour transport has already completed.
    internal WeatherDay Settle(int i, WeatherDay prior, int precipitation, int moisture, int potential, int shiftMC,
        int soilCapacity, int roots, int balance, double transportJm2, AirReading air)
    {
        if (_effects.Length != 0) Refresh(i);
        ref readonly var c = ref _columns[i];
        ref readonly var ground = ref c.Ground;
        ref readonly var ocean = ref _ocean[_effects.Length == 0 ? 0 : i];
        var land = c.Land;
        var sea = 1 - land;
        var priorHeat = _stores[i];
        var incident = _sun[i / _body.Columns];
        // Regional snow cover, not the albedo of a clean, fully covered snow field.
        var landAlbedo = ground.Albedo + (0.50 - ground.Albedo) * Math.Min(1, prior.SnowpackMm10 / 1000d);
        var ice = _ice?[i] ?? default;
        bool covered = ice.MassKgM2 > 0;
        double fraction = ice.Coverage;
        var seaAlbedo = covered ? fraction * 0.40 + (1 - fraction) * ocean.Albedo :
            _ice == null && priorHeat.WaterC10 < -18 ? 0.40 : ocean.Albedo;
        var transmission = land * ground.Transmission + sea * ocean.Transmission;
        var airSun = incident * AirAbsorption * transmission;
        var landSun = incident * (ClearSky - AirAbsorption) * ground.Transmission * (1 - landAlbedo);
        var seaSun = incident * (ClearSky - AirAbsorption) * ocean.Transmission * (1 - seaAlbedo);
        var landLoss = (1 - AirEmission) * Outgoing(priorHeat.Land * ground.InverseCapacity + c.Lapse);
        var seaLoss = (1 - AirEmission) * Outgoing(ice.TemperatureC ?? priorHeat.Water * ocean.InverseCapacity);
        double openNet = 0;
        if (covered && fraction < 1)
        {
            double openLoss = (1 - AirEmission) * Outgoing(SeaIce.InterfaceC);
            seaLoss = fraction * seaLoss + (1 - fraction) * openLoss;
            openNet = (1 - fraction) * (incident * (ClearSky - AirAbsorption) * ocean.Transmission *
                (1 - ocean.Albedo) - openLoss) * Seconds;
        }
        var airLoss = AirEmission * Outgoing(priorHeat.Air * c.InverseAirCapacity + land * c.Lapse);
        var landSource = ground.Heat;
        var waterSource = ocean.Heat;
        // Legacy temperature modifiers become explicit radiative forcing (3.5 W/m2 per K).
        var airSource = land * ground.AirHeat + sea * ocean.AirHeat + shiftMC * 0.0035;
        // A sustained external sink cannot withdraw more than the store has above absolute zero.
        var limited = false;
        if (landSource < 0 || waterSource < 0 || airSource < 0)
        {
            var lower = landLoss - landSun - (priorHeat.Land + ground.Capacity * Freezing) / Seconds;
            if (land > 0 && landSource < lower) { landSource = lower; limited = true; }
            lower = seaLoss - seaSun - (priorHeat.Water + ocean.Capacity * Freezing) / Seconds;
            if (sea > 0 && waterSource < lower) { waterSource = lower; limited = true; }
            lower = airLoss - airSun - (priorHeat.Air + transportJm2 + Freezing / c.InverseAirCapacity) / Seconds;
            if (airSource < lower) { airSource = lower; limited = true; }
        }
        var l = priorHeat.Land + (landSun - landLoss + landSource) * Seconds;
        var w = priorHeat.Water + (seaSun - seaLoss + waterSource) * Seconds;
        var a = priorHeat.Air + transportJm2 + (airSun - airLoss + airSource) * Seconds;

        // Implicit sensible exchange through a common air temperature cannot overshoot equilibrium.
        var landC = l * ground.InverseCapacity;
        double airC, waterExchange, cold = 0, openLossJm2 = 0;
        if (covered)
        {
            double airStore = a + land * ground.Coupling * landC;
            double airCapacity = 1 / c.InverseAirCapacity + land * ground.Coupling;
            // Open water stays at the phase boundary while ice remains. Both
            // surfaces exchange with the same implicitly solved air temperature.
            double openCoupling = Conductance * (1 - fraction);
            (waterExchange, cold) = ice.Exchange(w - priorHeat.Water - openNet,
                airStore + sea * openCoupling * SeaIce.InterfaceC, airCapacity + sea * openCoupling,
                sea, Conductance * fraction, Seconds, ocean.Capacity);
            if (fraction < 1)
            {
                double sharedAir = (airStore + sea * (waterExchange + openCoupling * SeaIce.InterfaceC)) /
                    (airCapacity + sea * openCoupling);
                double openExchange = openCoupling * (SeaIce.InterfaceC - sharedAir);
                waterExchange += openExchange;
                openLossJm2 = openExchange - openNet;
            }
            airC = (airStore + sea * waterExchange) / airCapacity;
            w += ice.EnergyJm2;
        }
        else
        {
            var waterC = w * ocean.InverseCapacity;
            airC = (a + land * ground.Coupling * landC + sea * ocean.Coupling * waterC) * c.ExchangeResponse;
            waterExchange = ocean.Coupling * (waterC - airC);
            if (_ice != null && sea > 0 && w - waterExchange < SeaIce.InterfaceC * ocean.Capacity)
            {
                // The first freezing step ends at the interface, not below it.
                airC = (a + land * ground.Coupling * landC + sea * Conductance * SeaIce.InterfaceC) /
                    (1 / c.InverseAirCapacity + land * ground.Coupling + sea * Conductance);
                waterExchange = Conductance * (SeaIce.InterfaceC - airC);
            }
        }
        var landExchange = ground.Coupling * (landC - airC);
        var exchange = land * landExchange + sea * waterExchange;
        l -= landExchange;
        w -= waterExchange;
        var terrestrial = 0;
        var marine = 0;
        if (land > 0 && l > 0)
            terrestrial = (int)Math.Min(Math.Round(potential * ground.Evaporation * land * roots / 100), land * l / Vaporization);
        if (sea > 0 && w > 0)
            marine = (int)Math.Min(Math.Round(potential * ocean.Evaporation * sea), sea * w / Vaporization);
        if (terrestrial + marine > 2000)
        {
            terrestrial = terrestrial * 2000 / (terrestrial + marine);
            marine = 2000 - terrestrial;
            limited = true;
        }
        precipitation = Math.Max(precipitation, moisture + terrestrial + marine - 2000);
        var condensation = precipitation * Vaporization;
        a += exchange + condensation;
        var temperature = Tenths(a * c.InverseAirCapacity);
        var freezing = temperature <= 0 ? precipitation * Fusion : 0;
        l += freezing;
        w += freezing;

        var melt = 0;
        if (prior.SnowpackMm10 > 0 && temperature > 0 && l > 0)
        {
            melt = (int)Math.Min(Math.Min(prior.SnowpackMm10, 2 * temperature), land * l / Fusion);
            l -= melt * Fusion / land;
            terrestrial = (int)Math.Min(terrestrial, Math.Max(0, land * l / Vaporization));
        }
        var anomaly = Math.Clamp(temperature - balance, -700, 700);
        // Depths are per whole cell. Assign the rounding remainder to the marine reservoir.
        var landPrecipitation = (int)Math.Round(land * precipitation);
        WeatherDay day;
        if (land == 0)
        {
            day = new(temperature, anomaly, temperature > 0 ? precipitation : 0, temperature <= 0 ? precipitation : 0,
                0, 0, 0, marine, 0, 0, false);
            l = 0;
            w -= marine * Vaporization;
        }
        else
        {
            day = WeatherEngine.SettleWater(prior, temperature, anomaly, landPrecipitation, false, 50,
                soilCapacity: soilCapacity, potentialEvaporation: terrestrial, meltLimit: melt);
            if (sea == 0)
            {
                w = 0;
                l -= day.EvaporationMm10 * Vaporization;
            }
            else
            {
                l -= day.EvaporationMm10 * Vaporization / land;
                w -= marine * Vaporization / sea;
                day = day with { EvaporationMm10 = day.EvaporationMm10 + marine,
                    RainMm10 = temperature > 0 ? precipitation : 0, SnowfallMm10 = temperature <= 0 ? precipitation : 0 };
            }
        }
        double marineClosing = w;
        if (_ice != null && sea > 0)
        {
            // Snowfall heat is already in w. It warms cold ice before melting any mass.
            if (_partialCover && !covered) openLossJm2 = SeaIce.InterfaceC * ocean.Capacity - w;
            double remainingCold = Math.Max(0, cold - freezing);
            if (_partialCover && covered && openLossJm2 < 0)
            {
                // Lateral melt removes its share of the floes' cold content too.
                double deficit = SeaIce.InterfaceC * ocean.Capacity - w;
                remainingCold *= deficit > 0 ? deficit / (deficit - openLossJm2) : 0;
            }
            var nextIce = SeaIce.Partition(ref w, ocean.Capacity, remainingCold);
            _ice[i] = _partialCover ? nextIce.WithCoverage(ice, openLossJm2, ocean.Capacity) : nextIce;
            if (!_ice[i].Valid(w, ocean.Capacity, _partialCover))
                throw new InvalidDataException($"Invalid sea ice at cell {_body.Cells[i].CellId}.");
            marineClosing = w + _ice[i].EnergyJm2;
        }
        var next = new HeatStores(l, w, a, Tenths(l * ground.InverseCapacity), Tenths(w * ocean.InverseCapacity));
        Validate(i, next, temperature);
        _stores[i] = next;
        _air[i] = air;
        _water[i] = new((long)prior.SoilMm10 + prior.SnowpackMm10, landPrecipitation, day.EvaporationMm10 - marine,
            day.RunoffMm10, (long)day.SoilMm10 + day.SnowpackMm10, precipitation - landPrecipitation, marine);
        if (c.Report >= 0)
            _reports[c.Report] = new(land * priorHeat.Land + sea * (priorHeat.Water + ice.EnergyJm2) + priorHeat.Air,
                land * l + sea * marineClosing + a,
                incident, airSun + land * landSun + sea * seaSun, airLoss + land * landLoss + sea * seaLoss,
                land * landSource + sea * waterSource, airSource, exchange / Seconds,
                day.EvaporationMm10 * Vaporization, condensation, melt * Fusion, freezing,
                land * landAlbedo + sea * seaAlbedo, transmission,
                land * ground.Capacity + sea * ocean.Capacity, ground.Evaporation * land + ocean.Evaporation * sea,
                limited || land > 0 && ground.Saturated || sea > 0 && ocean.Saturated) { TransportJm2 = transportJm2 };
        return day;
    }

    internal void Circulate()
    {
        if (_circulation == null) return;
        Diagnostics = _circulation.Advance(_air, _stores);
        foreach (int i in _circulation.Water)
        {
            var ocean = _ocean[_effects.Length == 0 ? 0 : i];
            ref var store = ref _stores[i];
            store = store with { WaterC10 = Tenths(store.Water * ocean.InverseCapacity) };
            Validate(i, store, Tenths(store.Air * _columns[i].InverseAirCapacity));
            int report = _columns[i].Report;
            if (report < 0) continue;
            var budget = _reports[report];
            double closing = store.Water + store.Air;
            _reports[report] = budget with { ClosingJm2 = closing, OceanTransportJm2 = closing - budget.ClosingJm2 };
        }
    }

    internal ThermalReading Read(int i)
    {
        ref readonly var c = ref _columns[i];
        var s = _stores[i];
        var ice = c.Land < 1 ? _ice?[i] : null;
        int marine = ice?.TemperatureC is double iceC ? Tenths(iceC) : s.WaterC10;
        if (ice is { Concentration: { } area, TemperatureC: { } surface })
            marine = Tenths(area * surface + (1 - area) * SeaIce.InterfaceC);
        return new((int)Math.Round(c.Land * s.LandC10 + (1 - c.Land) * marine),
            c.Land > 0 ? s.LandC10 : null, c.Land < 1 ? s.WaterC10 : null, c.Report < 0 ? null : _reports[c.Report])
            { Air = _air[i], Water = _water[i], Ice = ice };
    }

    private void Validate(int i, in HeatStores s, int temperature)
    {
        ref readonly var c = ref _columns[i];
        if (s.LandC10 is < -2732 or > 5000 || s.WaterC10 is < -2732 or > 5000 || temperature is < -2732 or > 5000 ||
            c.Land == 0 && s.Land != 0 || c.Land == 1 && s.Water != 0 ||
            !double.IsFinite(s.Land) || !double.IsFinite(s.Water) || !double.IsFinite(s.Air))
            throw new InvalidDataException($"Heat outside supported range at cell {_body.Cells[i].CellId}.");
    }

    internal HeatSnapshot Capture() => new([.. _stores], [.. _reports], [.. _air], [.. _water], [.. Crossings])
        { Ocean = Diagnostics, Ice = _ice?.ToArray() };

    internal void Restore(HeatSnapshot saved, CellSnapshot[] cells)
    {
        if ((saved.Ocean == null) != (_circulation == null) || saved.Ocean is { } d &&
            (d.Steps is < 0 or > 64 || d.PeakSpeedMs < 0 || d.PeakStressPa < 0 || d.MaxVolumeResidualM < 0 ||
             !double.IsFinite(d.PeakSpeedMs + d.PeakStressPa + d.PolewardWatts + d.MaxVolumeResidualM + d.HeatResidualJm2)))
            throw new InvalidDataException("Invalid ocean diagnostics or solver mismatch.");
        Diagnostics = saved.Ocean;
        if (saved.Ice?.Length != _ice?.Length || saved.Stores.Length != _stores.Length || saved.Reports.Length != _reports.Length ||
            saved.Air?.Length != _air.Length || saved.Water?.Length != _water.Length || saved.Crossings?.Length != Crossings.Length)
            throw new InvalidDataException("Invalid heat grid or report dimensions.");
        for (int i = 0; i < Crossings.Length; i++)
        {
            var flow = saved.Crossings[i];
            // Multiple passes can cross the same ridge in both directions in one day.
            long limit = MultiPass ? PhysicsWeatherEngine.MaxDailyCrossingPermille : 600;
            if (Math.Abs((long)flow.FromAToBPermille) > limit || flow.UpliftMm10 < 0 ||
                !MultiPass && flow.FromAToBPermille == 0 && flow.UpliftMm10 != 0 || _body.Crossings[i].BlockPercent == 100 && flow != default)
                throw new InvalidDataException("Invalid ridge transport report.");
        }
        for (var i = 0; i < cells.Length; i++)
        {
            var s = saved.Stores[i];
            Validate(i, s, cells[i].Day.TemperatureC10);
            if (_effects.Length != 0) Refresh(i);
            ref readonly var c = ref _columns[i];
            var water = saved.Water[i];
            var ice = saved.Ice?[i] ?? default;
            if (_ice != null && (c.Land == 1 ? ice != default : !ice.Valid(s.Water, _ocean[0].Capacity, _partialCover)))
                throw new InvalidDataException($"Invalid saved sea ice at cell {cells[i].CellId}.");
            var day = cells[i].Day;
            var precipitation = (long)day.RainMm10 + day.SnowfallMm10;
            if (water.OpeningLandMm10 < 0 || water.LandResidualMm10 != 0 || water.RunoffMm10 != day.RunoffMm10 ||
                water.ClosingLandMm10 != (long)day.SoilMm10 + day.SnowpackMm10 ||
                water.LandPrecipitationMm10 != Math.Round(c.Land * precipitation) ||
                water.MarinePrecipitationMm10 != precipitation - water.LandPrecipitationMm10 ||
                water.LandEvaporationMm10 < 0 || water.MarineEvaporationMm10 < 0 ||
                (long)water.LandEvaporationMm10 + water.MarineEvaporationMm10 != day.EvaporationMm10 ||
                c.Land == 0 && water.LandEvaporationMm10 != 0 || c.Land == 1 && water.MarineEvaporationMm10 != 0 ||
                day.SnowfallMm10 > 0 && day.SnowpackMm10 < water.LandPrecipitationMm10 ||
                saved.Air[i].PressureHpa10 <= 0 || saved.Air[i].UpliftMm10 < 0 || saved.Air[i].UpliftMm10 > precipitation)
                throw new InvalidDataException($"Invalid water or air report at cell {cells[i].CellId}.");
            if (Math.Round(10 * (s.Air * c.InverseAirCapacity)) != cells[i].Day.TemperatureC10 ||
                Math.Round(10 * (s.Land * c.Ground.InverseCapacity)) != s.LandC10 ||
                Math.Round(10 * (s.Water * _ocean[_effects.Length == 0 ? 0 : i].InverseCapacity)) != s.WaterC10 ||
                c.Report >= 0 && (Math.Abs(saved.Reports[c.Report].ResidualJm2) > 0.001 ||
                Math.Abs(saved.Reports[c.Report].ClosingJm2 - (c.Land * s.Land + (1 - c.Land) * (s.Water + ice.EnergyJm2) + s.Air)) > 0.001))
                throw new InvalidDataException($"Inconsistent heat balance at cell {cells[i].CellId}.");
        }
        saved.Stores.CopyTo(_stores, 0);
        saved.Ice?.CopyTo(_ice!, 0);
        saved.Reports.CopyTo(_reports, 0);
        saved.Air.CopyTo(_air, 0);
        saved.Water.CopyTo(_water, 0);
        saved.Crossings.CopyTo(Crossings, 0);
    }
}
