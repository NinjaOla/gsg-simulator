using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using WeatherSim.Layers;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Maps;

/// <summary>
/// One picture of the world for the browser, the game and the console, as compact binary (<see cref="MapFrame"/> reads it back):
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
        var header = JsonSerializer.SerializeToUtf8Bytes(new MapHeader
        {
            Nx = NX, Ny = NY, Sub = Sub, Time = w.Clock.Now, Layer = layer, Scale = Scale(layer), Flow = seaFlow ? "sea" : "air",
            DayHours = w.Options.DayHours,
            Declination = SunLayer.Declination(day, w.Options) * 180 / MathF.PI,
            MeanTemperature = GlobalMean(c => w.AirT[c]) - 273.15f,
            MeanRain = GlobalMean(w.Precip) * 24,
            ClimateDays = w.Climate.DaysRecorded,
            Storms = [.. w.Hurricanes.Where(s => s.Category >= 0).Select(s => new MapStorm(s.Name, s.Lat, s.Lon, s.Wind, s.Peak, s.Pressure, s.Category, s.Hours / 24f,
                MathF.Sqrt(Sq(s.MoveEast) + Sq(s.MoveNorth)), s.OverLand, [.. s.Track.Select(p => new[] { p.Lon, p.Lat, p.Wind })]))],
            Quakes = [.. w.Quakes.Select(q => new MapQuake(q.Lat, q.Lon, q.Size, q.Depth, w.Clock.Hour - q.Hour, q.Zone, q.Tsunami != null))],
            Eruptions = [.. w.Eruptions.Select(e => new MapEruption(e.Volcano, e.Lat, e.Lon, e.Size, w.Clock.Hour - e.Hour, w.Clock.Hour - e.Hour < e.Lasts))],
            Coasts = layer != "quake" ? [] : [.. Coasts(w)], Front = layer != "quake" ? [] : [.. Front(w)],
        }, MapHeader.Json);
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

/// <summary>Everything about one cell: its weather now, its subcells, and its last twelve months.</summary>
public sealed record PlaceReport
{
    public int Index { get; init; }
    public float Lat { get; init; }
    public float Lon { get; init; }
    public bool Land { get; init; }
    public float Height { get; init; }
    public float AirT { get; init; }
    public float GroundT { get; init; }
    public float? SeaT { get; init; }
    public float Pressure { get; init; }
    public float WindE { get; init; }
    public float WindN { get; init; }
    public float Rain { get; init; }
    public float Snow { get; init; }
    public float Cloud { get; init; }
    public float Sun { get; init; }
    public float Humidity { get; init; }
    public float DayLength { get; init; }
    public float CurrentE { get; init; }
    public float CurrentN { get; init; }
    public int Monsoon { get; init; }
    public float WindTurn { get; init; }
    public string? Range { get; init; }
    /// <summary>The most common ground type here that is not ordinary soil.</summary>
    public string? Ground { get; init; }
    public string? Zone { get; init; }
    public float Tsunami { get; init; }
    public double TsunamiHours { get; init; }
    public float Ash { get; init; }
    public float[] MonthlyRain { get; init; } = [];
    public float[] MonthlyT { get; init; } = [];
    public float[] MonthlyWindE { get; init; } = [];
    public float[] MonthlyWindN { get; init; } = [];
    /// <summary>The monthly values are for twelve parts of this year, see <see cref="YearPart"/>.</summary>
    public int YearDays { get; init; } = YearPart.Earth;
    public PlaceTile[] Tiles { get; init; } = [];

    /// <summary>False while the world's first year is still being recorded.</summary>
    public bool HasYear => MonthlyT.Length == 12 && MonthlyT.All(t => t > -200);

    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, MapHeader.Json);
    public static PlaceReport Decode(ReadOnlySpan<byte> bytes) => JsonSerializer.Deserialize<PlaceReport>(bytes, MapHeader.Json) ?? throw new InvalidDataException("Empty place report.");

    public static PlaceReport For(World w, float lat, float lon)
    {
        int i = ColOf(lon), j = RowOf(lat), c = C(i, j), f = F(i, j), low = World.Levels - 1;
        int a = w.Terrain.TileStart[c], b = w.Terrain.TileStart[c + 1];
        int[] months = [.. Enumerable.Range(0, 12)];
        return new()
        {
            Index = c, Lat = LatDeg(j), Lon = LonDeg(i), Land = w.Terrain.IsLand[c], Height = w.Terrain.Height[c],
            AirT = w.AirT[c] - 273.15f, GroundT = w.SurfaceT[c] - 273.15f, SeaT = w.Terrain.LandFraction[c] < 1 ? w.SeaT[f] - 273.15f : null,
            Pressure = ClimateLayer.SeaLevelPressure(w, c, f) / 100, WindE = w.WindEast(low, f), WindN = w.WindNorth(low, f),
            Rain = w.Rain[c], Snow = w.Snow[c], Cloud = w.Cloud[c], Sun = w.SunGround[c],
            Humidity = Math.Min(1, w.Q[low][f] / Physics.Qsat(w.ThetaToT(low, f), World.Mid[low] * w.Ps[f])),
            DayLength = SunLayer.DayLength(LatDeg(j), w.Clock.DayOfYear, w.Options),
            CurrentE = w.SeaEast(f), CurrentN = w.SeaNorth(f),
            Monsoon = w.Climate.Monsoon[c], WindTurn = ClimateLayer.WindTurn(w.Climate, c),
            Range = Enumerable.Range(a, b - a).Select(t => w.Terrain.TileRange[t]).Where(r => r >= 0).Select(r => w.Terrain.Ranges[r].Name).FirstOrDefault(),
            YearDays = w.Options.YearDays,
            Ground = Enumerable.Range(a, b - a).Where(t => w.Terrain.TileGround[t] != 0).GroupBy(t => w.Terrain.GroundOf(t).Name).MaxBy(g => g.Count())?.Key,
            Zone = w.Options.Planet.ZoneAt(LatDeg(j), LonDeg(i))?.Name, Tsunami = w.TsunamiHeight[c], TsunamiHours = w.TsunamiArrives[c] - w.Clock.Hour, Ash = w.Ash[c],
            MonthlyRain = [.. months.Select(m => w.Climate.Rain[m][c])], MonthlyT = [.. months.Select(m => w.Climate.AirT[m][c] - 273.15f)],
            MonthlyWindE = [.. months.Select(m => w.Climate.WindE[m][c])], MonthlyWindN = [.. months.Select(m => w.Climate.WindN[m][c])],
            Tiles = [.. Enumerable.Range(a, b - a).Select(t => new PlaceTile(w.Terrain.TileIsLand[t], w.Terrain.TileHeight[t], w.TileAirT[t] - 273.15f, w.TileRain[t] + w.TileSnow[t], w.SnowPack[t]))],
        };
    }
}
public sealed record PlaceTile(bool Land, float Height, float AirT, float Rain, float SnowPack);
