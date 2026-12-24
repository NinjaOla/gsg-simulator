using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using WeatherSim.Layers;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Web;

/// <summary>
/// One picture of the world for the browser, as compact binary:
///   int32 header length, JSON header (padded to 4 bytes),
///   int16[768 x 376] the chosen layer (value * scale, -32768 = nothing here),
///   int16[NX x NY] sea-level pressure in 0.1 hPa,
///   int16[NX x NY] x 2 flow east and north (wind in cm/s, or sea current in mm/s)
/// </summary>
public static class Frames
{
    public static readonly string[] Names = ["temperature", "rain", "pressure", "wind", "cloud", "sun", "sea", "current", "ice", "height", "monsoon", "hurricane", "quake", "ash"];
    const short None = short.MinValue;

    public static byte[] Build(World w, string layer)
    {
        const int SX = NX * Sub, SY = NY * Sub;
        bool sea = layer is "current" or "sea", seaFlow = sea || layer == "quake";
        double day = w.Clock.DayOfYear;
        var header = JsonSerializer.SerializeToUtf8Bytes(new
        {
            time = w.Clock.Now, layer, scale = Scale(layer), flow = seaFlow ? "sea" : "air",
            declination = SunLayer.Declination(day, w.Options.AxialTilt) * 180 / MathF.PI,
            meanTemperature = GlobalMean(c => w.AirT[c]) - 273.15f,
            meanRain = GlobalMean(w.Precip) * 24,
            climateDays = w.Climate.DaysRecorded,
            storms = w.Hurricanes.Where(s => s.Category >= 0).Select(s => new
            {
                name = s.Name, lat = s.Lat, lon = s.Lon, wind = s.Wind, peak = s.Peak, pressure = s.Pressure, category = s.Category, days = s.Hours / 24f,
                speed = MathF.Sqrt(Sq(s.MoveEast) + Sq(s.MoveNorth)), overLand = s.OverLand, track = s.Track.Select(p => new[] { p.Lon, p.Lat, p.Wind }),
            }),
            quakes = w.Quakes.Select(q => new { lat = q.Lat, lon = q.Lon, size = q.Size, depth = q.Depth, hours = w.Clock.Hour - q.Hour, zone = q.Zone, tsunami = q.Tsunami != null }),
            eruptions = w.Eruptions.Select(e => new { name = e.Volcano, lat = e.Lat, lon = e.Lon, size = e.Size, hours = w.Clock.Hour - e.Hour, blowing = w.Clock.Hour - e.Hour < e.Lasts }),
            coasts = layer != "quake" ? [] : Coasts(w), front = layer != "quake" ? [] : Front(w),
        });
        int pad = (4 - header.Length % 4) % 4, start = 4 + header.Length + pad;
        var buffer = new byte[start + 2 * (SX * SY + 3 * Cells)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, header.Length + pad);
        header.CopyTo(buffer, 4);
        buffer.AsSpan(4 + header.Length, pad).Fill((byte)' ');
        var data = MemoryMarshal.Cast<byte, short>(buffer.AsSpan(start));

        float scale = Scale(layer); bool own = layer is "hurricane" or "quake";       // these fill all subcells themselves
        if (layer == "hurricane") Gusts(w); else if (layer == "quake") Waves(w);
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j), f = F(i, j), a = w.Terrain.TileStart[c]; bool one = w.Terrain.TileStart[c + 1] - a == 1;
                short shared = (one && !own) || !PerTile(layer) ? Pack(Value(w, layer, c, f, a) * scale) : (short)0;
                for (int k = 0; k < Sub * Sub; k++)
                {
                    int t = one ? a : a + k;
                    short v = own ? Pack(_gust[((j * Sub) + k / Sub) * SX + i * Sub + k % Sub] * scale) : one || !PerTile(layer) ? shared : Pack(Value(w, layer, c, f, t) * scale);
                    if (sea && w.Terrain.TileIsLand[t]) v = None;
                    data[(j * Sub + k / Sub) * SX + i * Sub + k % Sub] = v;
                }
                int m = SX * SY + c, low = World.Levels - 1;
                data[m] = Pack(ClimateLayer.SeaLevelPressure(w, c, f) / 10);
                data[m + Cells] = Pack(seaFlow ? w.SeaEast(f) * 1000 : w.WindEast(low, f) * 100);
                data[m + 2 * Cells] = Pack(seaFlow ? w.SeaNorth(f) * 1000 : w.WindNorth(low, f) * 100);
            }
        return buffer;
    }

    /// <summary>Height of the tsunamis under way in open water, m: the whole way they will go, not only where they are now.</summary>
    static void Waves(World w)
    {
        Array.Clear(_gust);
        foreach (var t in w.Tsunamis) for (int s = 4 * Tsunami.SX; s < _gust.Length - 4 * Tsunami.SX; s++) _gust[s] = MathF.Max(_gust[s], t.AtSea[s]);   // not at the very poles
    }
    /// <summary>Coasts in their path: x and y of the subcell, height in cm, hours to go (negative = the wave has been there).</summary>
    static IEnumerable<int[]> Coasts(World w) => w.Tsunamis.SelectMany(t => t.Coasts.Select(c => new[] { c.X, c.Y, (int)(c.Height * 100), (int)MathF.Floor(c.Hours - (w.Clock.Hour - t.Quake.Hour)) }));
    /// <summary>Where the first wave is now: x, y, x, y, ...</summary>
    static List<int> Front(World w)
    {
        const int SX = NX * Sub, SY = NY * Sub; var list = new List<int>();
        foreach (var t in w.Tsunamis)
        {
            float now = w.Clock.Hour - t.Quake.Hour;
            for (int y = 1; y < SY - 1; y++)
                for (int x = 0; x < SX; x++)
                {
                    int s = y * SX + x;
                    if (t.AtSea[s] > 0 && t.Hours[s] <= now && (Next(t, y * SX + (x + 1) % SX) || Next(t, y * SX + (x + SX - 1) % SX) || Next(t, s + SX) || Next(t, s - SX))) { list.Add(x); list.Add(y); }
                }
            bool Next(Tsunami u, int s) => u.Hours[s] > now && u.AtSea[s] > 0;
        }
        return list;
    }

    /// <summary>Strongest wind in each subcell: the simulated wind, or that of a storm nearby if it is stronger. Shows the eye the cells cannot.</summary>
    static void Gusts(World w)
    {
        const int SX = NX * Sub, SY = NY * Sub; int low = World.Levels - 1;
        for (int y = 0; y < SY; y++)
            for (int x = 0; x < SX; x++) { int f = F(x / Sub, y / Sub); _gust[y * SX + x] = MathF.Sqrt(Sq(w.WindEast(low, f)) + Sq(w.WindNorth(low, f))); }
        foreach (var s in w.Hurricanes)
        {
            int mid = (int)((s.Lon + 180) / 360 * SX), row = (int)((s.Lat + 90) / 180 * SY);
            for (int y = Math.Max(0, row - 20); y <= Math.Min(SY - 1, row + 20); y++)
                for (int d = -40; d <= 40; d++)
                {
                    int x = (mid + d + SX) % SX; var (e, n) = s.Offset((y + 0.5f) * 180 / SY - 90, (x + 0.5f) * 360 / SX - 180);
                    ref float g = ref _gust[y * SX + x]; g = MathF.Max(g, s.WindAt(MathF.Sqrt(e * e + n * n)));
                }
        }
    }
    [ThreadStatic] static float[]? _gusts;
    static float[] _gust => _gusts ??= new float[NX * Sub * NY * Sub];

    static short Pack(float v) => float.IsNaN(v) ? None : (short)Math.Clamp(v, -32767, 32767);
    static bool PerTile(string layer) => layer is "temperature" or "rain" or "hurricane" or "ice" or "height" or "sea" or "current";
    static float Scale(string layer) => layer switch { "height" => 1, "sun" => 10, "monsoon" => 1, "pressure" => 10, "current" => 1000, _ => 100 };

    static float Value(World w, string layer, int c, int f, int t) => layer switch
    {
        "temperature" => w.TileAirT[t] - 273.15f,
        "rain" => w.TileSnow[t] > w.TileRain[t] ? -w.TileSnow[t] : w.TileRain[t],      // mm per hour; snow is negative
        "pressure" => ClimateLayer.SeaLevelPressure(w, c, f) / 100,
        "wind" => MathF.Sqrt(Sq(w.WindEast(World.Levels - 1, f)) + Sq(w.WindNorth(World.Levels - 1, f))),
        "cloud" => w.Cloud[c],
        "sun" => w.SunGround[c],
        "sea" => w.SeaT[f] - 273.15f,
        "current" => MathF.Sqrt(Sq(w.SeaEast(f)) + Sq(w.SeaNorth(f))),
        "ice" => w.Terrain.TileIsLand[t] ? MathF.Min(w.SnowPack[t], 300) : MathF.Min(w.Ice[c], 1) * 300,
        "height" => w.Terrain.TileIsLand[t] ? w.Terrain.TileHeight[t] : float.NaN,
        "monsoon" => w.Climate.Monsoon[c],
        "ash" => 100 * (1 - MathF.Exp(-0.35f * w.Ash[c])),                                // share of a high sun it takes away, %
        _ => 0,
    };
    static float Sq(float x) => x * x;
}

public static class CellReport
{
    public static object For(World w, float lat, float lon)
    {
        int i = ColOf(lon), j = RowOf(lat), c = C(i, j), f = F(i, j), low = World.Levels - 1;
        int a = w.Terrain.TileStart[c], b = w.Terrain.TileStart[c + 1];
        float e = w.WindEast(low, f), n = w.WindNorth(low, f);
        int[] months = Enumerable.Range(0, 12).ToArray();
        return new
        {
            index = c, lat = LatDeg(j), lon = LonDeg(i), land = w.Terrain.IsLand[c], height = w.Terrain.Height[c],
            airT = w.AirT[c] - 273.15f, groundT = w.SurfaceT[c] - 273.15f, seaT = w.Terrain.LandFraction[c] < 1 ? w.SeaT[f] - 273.15f : (float?)null,
            pressure = ClimateLayer.SeaLevelPressure(w, c, f) / 100, windE = e, windN = n,
            rain = w.Rain[c], snow = w.Snow[c], cloud = w.Cloud[c], sun = w.SunGround[c],
            humidity = Math.Min(1, w.Q[low][f] / Physics.Qsat(w.ThetaToT(low, f), World.Mid[low] * w.Ps[f])),
            dayLength = SunLayer.DayLength(LatDeg(j), w.Clock.DayOfYear, w.Options.AxialTilt),
            currentE = w.SeaEast(f), currentN = w.SeaNorth(f),
            monsoon = w.Climate.Monsoon[c], windTurn = ClimateLayer.WindTurn(w.Climate, c),
            range = Enumerable.Range(a, b - a).Select(t => w.Terrain.TileRange[t]).Where(r => r >= 0).Select(r => w.Terrain.Ranges[r].Name).FirstOrDefault(),
            zone = Geography.QuakeZone.At(LatDeg(j), LonDeg(i))?.Name, tsunami = w.TsunamiHeight[c], tsunamiHours = w.TsunamiArrives[c] - w.Clock.Hour, ash = w.Ash[c],
            monthlyRain = months.Select(m => w.Climate.Rain[m][c]), monthlyT = months.Select(m => w.Climate.AirT[m][c] - 273.15f),
            monthlyWindE = months.Select(m => w.Climate.WindE[m][c]), monthlyWindN = months.Select(m => w.Climate.WindN[m][c]),
            tiles = Enumerable.Range(a, b - a).Select(t => new
            {
                land = w.Terrain.TileIsLand[t], height = w.Terrain.TileHeight[t], airT = w.TileAirT[t] - 273.15f, rain = w.TileRain[t] + w.TileSnow[t], snowPack = w.SnowPack[t],
            }),
        };
    }
}
