namespace SimEngine.Game.Weather;

public sealed partial class EarthWeather
{
    private readonly record struct AirLink(int Index, int East, int North, int Km);
    private AirLink[][] _airLinks = [];
    private int[] _pressure = [];
    private readonly record struct Drift(int From, int Weight, int EastMs10, int NorthMs10);
    private Drift[] _drift = [];

    private void InitializeAirLinks(BodyMap body, Dictionary<uint, int> indices)
    {
        _pressure = new int[_regions.Length];
        _drift = new Drift[_regions.Length];
        _airLinks = new AirLink[_regions.Length][];
        for (var i = 0; i < _regions.Length; i++)
        {
            var here = _regions[i];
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
                links.Add(new(index, (int)(east * 100 / length), (int)(north * 100L / length),
                    Math.Max(1, (int)(length * 111 / 1_000_000))));
            }
            _airLinks[i] = [.. links];
        }
    }

    private void DiagnosePressure(int season, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        // Proxy for thermal lows and highs, not a prognostic air-mass solver. Units: tenths of hPa.
        for (var i = 0; i < _pressure.Length; i++)
        {
            // A local weather innovation does not heat the whole air column.
            var shift = (local.IsEmpty ? global : local[i]).ShiftMC;
            var target = SolarBalanceC10(_regions[i], season) + WeatherFactors.Round(shift, 100);
            _balance[i] = target;
            // Seasonal land-sea heating contrast at the same latitude, including equatorial trade inflow.
            var latitude = Math.Abs(_regions[i].LatitudeE6 / 1_000_000);
            var contrast = (_regions[i].LatitudeE6 / 100_000) * season / 5000;
            _onshore[i] = Math.Clamp(contrast * 3 + Math.Max(0, 40 - 4 * latitude), 0,
                Math.Clamp(200 - 4 * latitude, 25, 100));
            var departure = target + (_today[i].TemperatureC10 - target) / 4 - AnnualBalanceC10(_regions[i]);
            _pressure[i] = 10133 - Math.Clamp(departure * 7 / 10, -350, 350);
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
            var turn = _regions[i].LatitudeE6 / 1_000_000;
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
}
