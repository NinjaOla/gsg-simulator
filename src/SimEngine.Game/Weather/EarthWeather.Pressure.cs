namespace SimEngine.Game.Weather;

public sealed partial class EarthWeather
{
    private readonly record struct AirLink(int Index, int East, int North, int Km);
    private AirLink[][] _airLinks = [];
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
        _airLinks = new AirLink[_regions.Length][];
        if (body.Planet != null)
        {
            _momentum = new PlanetaryWind[_regions.Length];
            _velocity = new WindVelocity[_regions.Length];
            _travel = new (double, double)[_regions.Length];
        }
        for (var i = 0; i < _regions.Length; i++)
        {
            var here = _regions[i];
            if (body.Planet is { } world)
            {
                double land = body.Cells[i].Physical!.LandFractionE6 / 1e6;
                double drag = land * body.Materials[i].WindDrag + (1 - land) * body.Ocean!.WindDrag;
                _momentum[i] = new(world.SignedRotationRate, here.LatitudeE6 / 1e6, drag);
            }
            var latitude = here.LatitudeE6 / 1_000_000;
            _turn[i] = body.Planet is { } settings ? latitude * 24 * settings.Direction / settings.DayHours : latitude;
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
                var distance = body.Planet is { } planet ? length * Math.PI * planet.RadiusKm / 180_000_000 :
                    length * 111 / 1_000_000;
                links.Add(new(index, (int)(east * 100 / length), (int)(north * 100L / length), Math.Max(1, (int)distance)));
            }
            _airLinks[i] = [.. links];
        }
    }

    private void DiagnosePressure(int season, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        // Proxy for thermal lows and highs, not a prognostic air-mass solver. Units: tenths of hPa.
        var reference = Heat?.ReferencePressureHpa10 ?? 10133;
        for (var i = 0; i < _pressure.Length; i++)
        {
            // A local weather innovation does not heat the whole air column.
            var shift = (local.IsEmpty ? global : local[i]).ShiftMC;
            var target = Heat?.AnnualC10(i) ?? (SolarBalanceC10(i, season) + WeatherFactors.Round(shift, 100));
            _balance[i] = target;
            // Seasonal land-sea heating contrast at the same latitude, including equatorial trade inflow.
            var latitude = Math.Abs(_regions[i].LatitudeE6 / 1_000_000);
            var contrast = (_regions[i].LatitudeE6 / 100_000) * season / 5000;
            _onshore[i] = Math.Clamp(contrast * 3 + Math.Max(0, 40 - 4 * latitude), 0,
                Math.Clamp(200 - 4 * latitude, 25, 100));
            var departure = Heat != null ? _today[i].TemperatureC10 - target :
                target + (_today[i].TemperatureC10 - target) / 4 - AnnualBalanceC10(_regions[i]);
            _pressure[i] = reference - Math.Clamp(departure * 7 / 10, -350, 350);
            if (Heat != null) _onshore[i] = 0;
        }
        for (var i = 0; i < _pressure.Length; i++)
        {
            if (_velocity != null)
            {
                _drift[i] = AdvanceWind(i, ref _velocity[i]);
                continue;
            }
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

    private Drift AdvanceWind(int i, ref WindVelocity velocity)
    {
        double east = 0, north = 0, eastWeight = 0, northWeight = 0;
        foreach (var link in _airLinks[i])
        {
            // Pressure is in 10 Pa units, distances in km. Exclude static altitude pressure.
            double acceleration = (_pressure[i] - _pressure[link.Index]) * 10d / (1200 * (double)link.Km);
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
