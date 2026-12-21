namespace SimEngine.Game.Weather;

internal sealed partial class PhysicsWeatherEngine
{
    private readonly record struct AirLink(int Index, int East, int North, int Km);
    private AirLink[][] _airLinks = [];
    private readonly record struct WindLink(int Index, double East, double North, double Metres);
    private WindLink[][] _windLinks = [];
    private PlanetaryPressure? _adjustment;
    private double[]? _advectedPressure;
    private static readonly double PressureMemory = Math.Exp(-0.5); // Two-day e-folding time.
    private int[] _pressure = [];
    private int[] _turn = [];
    private readonly record struct Drift(int From, int Weight, int EastMs10, int NorthMs10);
    private Drift[] _drift = [];
    private PlanetaryWind[] _momentum = [];
    private WindVelocity[]? _velocity;
    private (double East, double North)[] _travel = [];

    private void InitializeAirLinks(BodyMap body, Dictionary<uint, int> indices)
    {
        _pressure = new int[_regions.Length];
        _turn = new int[_regions.Length];
        _drift = new Drift[_regions.Length];
        if (body.Planet != null)
        {
            _adjustment = new(body);
            _windLinks = new WindLink[_regions.Length][];
            _momentum = new PlanetaryWind[_regions.Length];
            _velocity = new WindVelocity[_regions.Length];
            _travel = new (double, double)[_regions.Length];
        }
        else _airLinks = new AirLink[_regions.Length][];
        for (var i = 0; i < _regions.Length; i++)
        {
            var here = _regions[i];
            if (body.Planet is { } world)
            {
                _momentum[i] = Momentum(body, i, 86400);
                var faces = new List<WindLink>();
                double scale = Math.PI * world.RadiusKm * 1000 / 180e6;
                foreach (var neighbor in body.Cells[i].Neighbors.OrderBy(n => n.CellId))
                {
                    var index = indices[neighbor.CellId];
                    var there = _regions[index];
                    double latitudeRad = (here.LatitudeE6 + there.LatitudeE6) * (Math.PI / 360e6);
                    double dx = Math.IEEERemainder(there.LongitudeE6 - here.LongitudeE6, 360e6) * scale * Math.Cos(latitudeRad);
                    double dy = (there.LatitudeE6 - here.LatitudeE6) * scale;
                    if (dy == 0 && Math.Abs(here.LatitudeE6) == 90000000) continue;
                    double distanceM = Math.Sqrt(dx * dx + dy * dy);
                    faces.Add(new(index, dx / distanceM, dy / distanceM, distanceM));
                }
                _windLinks[i] = [.. faces];
                continue;
            }
            var latitude = here.LatitudeE6 / 1_000_000;
            _turn[i] = latitude;
            var links = new List<AirLink>();
            foreach (var neighbor in body.Cells[i].Neighbors.OrderBy(n => n.CellId))
            {
                var index = indices[neighbor.CellId];
                var there = _regions[index];
                var lon = there.LongitudeE6 - here.LongitudeE6;
                if (lon > 180_000_000) lon -= 360_000_000;
                if (lon < -180_000_000) lon += 360_000_000;
                var lat = (here.LatitudeE6 + there.LatitudeE6) / 200_000;
                // Integer approximation to cos(latitude) for deterministic longitude spacing.
                var cos = 4 * (810000 - lat * lat) * 100L / (3240000 + lat * lat);
                var east = lon * cos / 100;
                var north = there.LatitudeE6 - here.LatitudeE6;
                var length = Math.Abs(east) + Math.Abs(north);
                if (length == 0) continue;
                var distance = length * 111 / 1_000_000;
                links.Add(new(index, (int)(east * 100 / length), (int)(north * 100L / length), Math.Max(1, (int)distance)));
            }
            _airLinks[i] = [.. links];
        }
    }

    private static PlanetaryWind Momentum(BodyMap body, int i, double seconds)
    {
        double land = body.Cells[i].Physical!.LandFractionE6 / 1e6;
        double drag = land * body.Materials[i].WindDrag + (1 - land) * body.Ocean!.WindDrag;
        return new(body.Planet!.SignedRotationRate, body.Cells[i].LatitudeE6 / 1e6, drag, seconds);
    }

    private void DiagnosePressure(int season, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        // Proxy for thermal lows and highs, not a prognostic air-mass solver. Units: tenths of hPa.
        var reference = Heat?.ReferencePressureHpa10 ?? 10133;
        if (_adjustment != null)
        {
            var anomaly = _adjustment.AnomalyPa;
            for (int i = 0; i < anomaly.Length; i++)
            {
                _balance[i] = Heat!.AnnualC10(i);
                double departure = _today[i].TemperatureC10 - _balance[i];
                if (_fourHour != null) departure += 10 * _transport[i].AirJm2 * Heat.InverseAirCapacity(i);
                anomaly[i] = -Math.Clamp(departure * 7, -3500, 3500);
                if (_advectedPressure != null)
                    anomaly[i] += PressureMemory * (_advectedPressure[i] - anomaly[i]);
            }
            _adjustment.Adjust();
            for (int i = 0; i < anomaly.Length; i++)
            {
                _pressure[i] = reference + (int)Math.Round(anomaly[i] / 10);
                _drift[i] = AdvanceWind(i, ref _velocity![i], anomaly);
                if (_advectedPressure != null) _advectedPressure[i] = anomaly[i];
            }
            return;
        }
        for (var i = 0; i < _pressure.Length; i++)
        {
            // A local weather innovation does not heat the whole air column.
            var shift = (local.IsEmpty ? global : local[i]).ShiftMC;
            var target = SolarBalanceC10(i, season) + WeatherFactors.Round(shift, 100);
            _balance[i] = target;
            // Seasonal land-sea heating contrast at the same latitude, including equatorial trade inflow.
            var latitude = Math.Abs(_regions[i].LatitudeE6 / 1_000_000);
            var contrast = (_regions[i].LatitudeE6 / 100_000) * season / 5000;
            _onshore[i] = Math.Clamp(contrast * 3 + Math.Max(0, 40 - 4 * latitude), 0,
                Math.Clamp(200 - 4 * latitude, 25, 100));
            var departure = target + (_today[i].TemperatureC10 - target) / 4 - AnnualBalanceC10(_regions[i]);
            _pressure[i] = reference - Math.Clamp(departure * 7 / 10, -350, 350);
        }
        for (var i = 0; i < _pressure.Length; i++)
        {
            int east = 0, north = 0, eastWeight = 0, northWeight = 0;
            foreach (var link in _airLinks[i])
            {
                // A drop of 1 hPa per 100 km drives a 5 m/s response before turning.
                var force = Math.Clamp((_pressure[i] - _pressure[link.Index]) * 500 / link.Km, -200, 200);
                east += force * link.East;
                north += force * link.North;
                eastWeight += Math.Abs(link.East);
                northWeight += Math.Abs(link.North);
            }
            east /= Math.Max(1, eastWeight);
            north /= Math.Max(1, northWeight);
            var turn = _turn[i];
            var drag = 100 + Math.Abs(turn);
            var u = (100 * east + turn * north) / drag;
            var v = (100 * north - turn * east) / drag;
            var from = i;
            var speed = 0;
            var km = 1;
            foreach (var link in _airLinks[i])
            {
                var incoming = -(link.East * u + link.North * v) / 100;
                if (incoming <= speed) continue;
                (from, speed, km) = (link.Index, incoming, link.Km);
            }
            // Treat the diagnosed wind as sustained for six hours, not an entire day.
            var weight = Math.Min(5000, speed * 21600 / km);
            _drift[i] = new(from, weight * (100 - _regions[i].RidgeBlockPercent) / 100, u, v);
        }
    }

    private Drift AdvanceWind(int i, ref WindVelocity velocity, double[] anomalyPa)
    {
        double east = 0, north = 0, eastWeight = 0, northWeight = 0;
        foreach (var link in _windLinks[i])
        {
            double acceleration = (anomalyPa[i] - anomalyPa[link.Index]) / (1.2 * link.Metres);
            east += acceleration * link.East;
            north += acceleration * link.North;
            eastWeight += Math.Abs(link.East);
            northWeight += Math.Abs(link.North);
        }
        var travel = _momentum[i].Advance(ref velocity, east / Math.Max(1, eastWeight), north / Math.Max(1, northWeight));
        _travel[i] = travel;
        return new(i, 0,
            (int)Math.Round(travel.East / 8640), (int)Math.Round(travel.North / 8640));
    }
}
