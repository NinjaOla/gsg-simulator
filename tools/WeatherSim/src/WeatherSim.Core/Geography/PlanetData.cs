using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Geography;

/// <summary>
/// The ground of a planet: heights and land, lakes, mountain ranges, ice sheets, plate edges and volcanoes. Never changes, so simulations share it.
/// The game reads it from the folder climate/simulated/ of a pack. <see cref="Earth"/> is the same folder of the game's Earth, built into this library.
/// </summary>
public sealed class PlanetData
{
    /// <summary>Subcells of the map: 768 from 180 W to 180 E, 376 from the south pole to the north.</summary>
    public const int Width = 768, Height = 376;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, AllowDuplicateProperties = false,
    };

    static readonly Lazy<PlanetData> _earth = new(() =>
    {
        using var geography = new StreamReader(Open("geography.json")); using var terrain = Open("terrain.bin.gz");
        using var zones = new StreamReader(Open("quake-zones.csv")); using var plates = new StreamReader(Open("plates.csv")); using var volcanoes = new StreamReader(Open("volcanoes.csv"));
        return new(terrain, geography.ReadToEnd(), zones, plates, volcanoes);
        static Stream Open(string name) => typeof(PlanetData).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException($"{name} is missing from the build.");
    });
    public static PlanetData Earth => _earth.Value;

    readonly short[] _elevation, _ridge; readonly byte[] _land;
    /// <summary>Average height in metres, below zero at sea.</summary>
    internal ReadOnlySpan<short> Elevation => _elevation;
    /// <summary>Highest ground, m.</summary>
    internal ReadOnlySpan<short> Ridge => _ridge;
    /// <summary>Share of land, 0 to 255. 128 and more counts as land.</summary>
    internal ReadOnlySpan<byte> Land => _land;

    public IReadOnlyList<Lake> Lakes { get; }
    public IReadOnlyList<MountainRange> Ranges { get; }
    public IReadOnlyList<IceSheet> IceSheets { get; }
    /// <summary>Ground that is not ordinary soil. Where areas overlap, the last type counts.</summary>
    public IReadOnlyList<GroundType> GroundTypes { get; }
    /// <summary>The seas where hurricanes are looked for. On Earth the South Atlantic is left out: it is too cool and windy aloft.</summary>
    public IReadOnlyList<Layers.HurricaneBasin> HurricaneSeas { get; }
    /// <summary>
    /// The cold sides of strong currents, from where they leave the coast: the Kuroshio and the Gulf Stream. Water does not cross these lines.
    /// They run east, and north where they step to another row.
    /// </summary>
    public IReadOnlyList<(float Lat, float Lon)[]> CurrentFronts { get; }
    /// <summary>Where cold, salty water sinks into the deep sea, or null.</summary>
    public Layers.SinkingSea? Sinking { get; }
    /// <summary>Points on land that is narrower than a cell but keeps two seas apart.</summary>
    public IReadOnlyList<(float Lat, float Lon)> LandBridges { get; }
    /// <summary>Lines from west to east that waves cannot cross, where land narrower than a subcell has holes in it.</summary>
    public IReadOnlyList<SeaWall> SeaWalls { get; }
    /// <summary>In the order of the file. Where zones overlap, the first one counts.</summary>
    public IReadOnlyList<QuakeZone> Zones { get; }
    public IReadOnlyList<PlateEdge> Edges { get; }
    public IReadOnlyList<Volcano> Volcanoes { get; }

    /// <param name="terrain">Gzip of height (int16), land (byte) and highest point (int16), each for all subcells from the south-west corner eastwards.</param>
    /// <param name="geography">JSON with lakes, mountainRanges, iceSheets, groundTypes, landBridges, seaWalls, hurricaneSeas, currentFronts and sinkingSea, all optional.</param>
    /// <param name="zones">Like <paramref name="plates"/> and <paramref name="volcanoes"/> a table with a heading, or null for a planet without any.</param>
    /// <exception cref="InvalidDataException">Something in the files is wrong.</exception>
    public PlanetData(Stream terrain, string geography, TextReader? zones = null, TextReader? plates = null, TextReader? volcanoes = null)
    {
        const int n = Width * Height;
        var bytes = new byte[n * 5];
        try
        {
            using var gz = new GZipStream(terrain, CompressionMode.Decompress, leaveOpen: true);
            gz.ReadExactly(bytes);
            if (gz.ReadByte() >= 0) throw new InvalidDataException($"terrain has more than {Width} x {Height} subcells.");
        }
        catch (EndOfStreamException e) { throw new InvalidDataException($"terrain has fewer than {Width} x {Height} subcells.", e); }
        _elevation = MemoryMarshal.Cast<byte, short>(bytes.AsSpan(0, n * 2)).ToArray(); _land = bytes[(n * 2)..(n * 3)]; _ridge = MemoryMarshal.Cast<byte, short>(bytes.AsSpan(n * 3)).ToArray();

        GeographyFile file;
        try { file = JsonSerializer.Deserialize<GeographyFile>(geography, Json) ?? throw new InvalidDataException("geography is empty."); }
        catch (JsonException e) { throw new InvalidDataException($"geography: {e.Message}", e); }
        Lakes = [.. Each(file.Lakes).Select(l => new Lake(l.Key, l.Value.Surface, l.Value.Depth, Points(l.Key, l.Value.Shore, 3)))];
        if (Lakes.FirstOrDefault(l => !(l.Depth > 0)) is { } dry) throw new InvalidDataException($"geography: the depth of {dry.Name} must be more than 0.");
        Ranges = [.. Each(file.MountainRanges).Select(m => new MountainRange(m.Key, m.Value.HalfWidthKm, m.Value.MinElevation, Points(m.Key, m.Value.Spine, 2))
        {
            Ridge = [.. (m.Value.Ridge ?? []).Select(p => p is [var lat, var lon, var top] && OnGlobe(lat, lon) ? (lat, lon, top) : throw new InvalidDataException($"geography: the ridge of {m.Key} needs [latitude, longitude, height]."))],
        })];
        IceSheets = [.. Each(file.IceSheets).Select(i => new IceSheet(i.Key, i.Value.MinElevation, Points(i.Key, i.Value.Shore, 3)))];
        GroundTypes = [.. Each(file.GroundTypes).Select(g => new GroundType(g.Key, g.Value.Reflects, g.Value.SoilWaterMm, g.Value.HeatStorage, g.Value.Plants, [.. (g.Value.Areas ?? []).Select(a => Points(g.Key, a, 3))]))];
        foreach (var g in GroundTypes)
            if (g.Reflects is not (>= 0.02f and <= 0.9f) || g.SoilWater is not (>= 1 and <= 500) || g.HeatStorage is not (>= 0.2f and <= 5))
                throw new InvalidDataException($"geography: {g.Name} needs reflects 0.02 to 0.9, soilWaterMm 1 to 500 and heatStorage 0.2 to 5.");
        if (GroundTypes.Count > 255) throw new InvalidDataException("geography: at most 255 groundTypes.");
        LandBridges = [.. Each(file.LandBridges).SelectMany(b => Points(b.Key, b.Value, 1))];
        SeaWalls = [.. Each(file.SeaWalls).Select(w => OnGlobe(w.Value.Latitude, w.Value.West) && OnGlobe(w.Value.Latitude, w.Value.East) && w.Value.West < w.Value.East && w.Value.East < 180 ? w.Value
            : throw new InvalidDataException($"geography: the sea wall {w.Key} needs a latitude, and a west that is less than its east."))];

        HurricaneSeas = [.. Each(file.HurricaneSeas).Select(s => s.Value is { South: >= -90, North: <= 90, West: >= -180 and <= 180, East: <= 540 } && s.Value.South < s.Value.North && s.Value.West < s.Value.East
            ? new Layers.HurricaneBasin(s.Key, s.Value.South, s.Value.North, s.Value.West, s.Value.East)
            : throw new InvalidDataException($"geography: the hurricane sea {s.Key} needs a south below its north, and a west below its east. East may be over 180 to cross the date line."))];
        Sinking = file.SinkingSea;
        if (Sinking is { IsValid: false }) throw new InvalidDataException("geography: sinkingSea needs a strength from 0 to 200, a contrast from 0 to 60, and areas with a south below their north and a west below their east.");
        CurrentFronts = [.. Each(file.CurrentFronts).Select(f => Points(f.Key, f.Value, 2))];
        foreach (var (name, front) in Each(file.CurrentFronts))
            if (Enumerable.Range(1, front.Length - 1).Any(n => front[n][0] < front[n - 1][0] || Globe.Wrap(front[n][1] - front[n - 1][1]) <= 0))
                throw new InvalidDataException($"geography: the current front {name} must run east, and never south.");

        Zones = [.. Rows(zones, "quake-zones", 10, r => new QuakeZone(r[0], r[1] == "yes", Number(r[2]), (float)Number(r[3]), Number(r[4]), (int)Number(r[5]),
            (float)Number(r[6]), (float)Number(r[7]), (float)Number(r[8]), (float)Number(r[9])))];
        Edges = [.. Rows(plates, "plates", 6, r => new PlateEdge((float)Number(r[0]), (float)Number(r[1]), (float)Number(r[2]), (float)Number(r[3]), r[4], (float)Number(r[5])))
            .Select(e => e with { Zone = ZoneAt(0.5f * (e.Lat1 + e.Lat2), e.Lon1) })];
        Volcanoes = [.. Rows(volcanoes, "volcanoes", 5, r => new Volcano(r[1], Zones.FirstOrDefault(z => z.Name == r[0]) ?? throw new InvalidDataException($"volcanoes: {r[1]} is in the unknown zone '{r[0]}'."),
            (float)Number(r[2]), (float)Number(r[3]), (float)Number(r[4])))];
        foreach (var z in Zones) { z.Edges = [.. Edges.Where(e => e.Zone == z)]; z.Volcanoes = [.. Volcanoes.Where(v => v.Zone == z)]; }
    }

    public QuakeZone? ZoneAt(float lat, float lon) => Zones.FirstOrDefault(z => z.Contains(lat, lon));

    /// <summary>By name, or the start or any part of one. Case does not matter. The name of a zone gives its busiest volcano.</summary>
    public Volcano? FindVolcano(string name) => name.Length == 0 ? null :
        Volcanoes.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Volcanoes.FirstOrDefault(v => v.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
        ?? Volcanoes.FirstOrDefault(v => v.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) ?? Volcanoes.FirstOrDefault(v => v.Zone.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Which subcells are land, for coastlines. Lakes are not.</summary>
    public bool[] LandMask => _mask ??= Mask();
    bool[]? _mask;
    bool[] Mask()
    {
        var ground = new Terrain(new SimOptions { Planet = this }); int sx = NX * Sub, sy = NY * Sub;
        var land = new bool[sx * sy];
        for (int y = 0; y < sy; y++) for (int x = 0; x < sx; x++) land[y * sx + x] = ground.TileIsLand[ground.TileAt(x, y)];
        return land;
    }

    static IEnumerable<KeyValuePair<string, T>> Each<T>(OrderedDictionary<string, T>? items) => items ?? [];
    static bool OnGlobe(float lat, float lon) => lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
    static (float Lat, float Lon)[] Points(string name, float[][] points, int least) => points.Length >= least && points.All(p => p.Length == 2 && OnGlobe(p[0], p[1]))
        ? [.. points.Select(p => (p[0], p[1]))] : throw new InvalidDataException($"geography: {name} needs {least} or more points [latitude, longitude].");

    static IEnumerable<T> Rows<T>(TextReader? table, string name, int columns, Func<string[], T> read)
    {
        table?.ReadLine();
        for (int n = 2; table?.ReadLine() is { } line; n++)
        {
            if (line.Length == 0) continue;
            var cells = line.Split(',');
            if (cells.Length != columns) throw new InvalidDataException($"{name}: line {n} needs {columns} columns.");
            T row;
            try { row = read(cells); }
            catch (FormatException e) { throw new InvalidDataException($"{name}: line {n} has a number that cannot be read.", e); }
            yield return row;
        }
    }
    static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    sealed record GeographyFile
    {
        public OrderedDictionary<string, LakeFile>? Lakes { get; init; }
        public OrderedDictionary<string, RangeFile>? MountainRanges { get; init; }
        public OrderedDictionary<string, IceFile>? IceSheets { get; init; }
        public OrderedDictionary<string, GroundFile>? GroundTypes { get; init; }
        public OrderedDictionary<string, SeaFile>? HurricaneSeas { get; init; }
        public OrderedDictionary<string, float[][]>? CurrentFronts { get; init; }
        public Layers.SinkingSea? SinkingSea { get; init; }
        public OrderedDictionary<string, float[][]>? LandBridges { get; init; }
        public OrderedDictionary<string, SeaWall>? SeaWalls { get; init; }
    }
    sealed record LakeFile(float Surface, float Depth, float[][] Shore);
    sealed record RangeFile(float HalfWidthKm, float MinElevation, float[][] Spine) { public float[][]? Ridge { get; init; } }
    sealed record SeaFile(float South, float North, float West, float East);
    sealed record IceFile(float MinElevation, float[][] Shore);
    sealed record GroundFile
    {
        public float Reflects { get; init; } = GroundType.Soil.Reflects;
        public float SoilWaterMm { get; init; } = GroundType.Soil.SoilWater;
        public float HeatStorage { get; init; } = GroundType.Soil.HeatStorage;
        public bool Plants { get; init; } = GroundType.Soil.Plants;
        public float[][][]? Areas { get; init; }
    }
}

/// <summary>Permanent ice on all land above a height within an outline.</summary>
public sealed record IceSheet(string Name, float MinElevation, (float Lat, float Lon)[] Shore)
{
    public bool Covers(float lat, float lon, float height) => height > MinElevation && Outline.Contains(Shore, lat, lon);
}

/// <summary>What the ground is made of. Rain, snow and plants work on top of it.</summary>
/// <param name="Reflects">Share of sunlight that dry, bare ground sends back.</param>
/// <param name="SoilWater">Water it can hold, mm. The rest runs off.</param>
/// <param name="HeatStorage">Heat needed to warm it, compared with ordinary soil. Little gives hot days and cold nights.</param>
/// <param name="Plants">False = stays bare however much it rains.</param>
/// <param name="Areas">Outlines of where it is.</param>
public sealed record GroundType(string Name, float Reflects, float SoilWater, float HeatStorage, bool Plants, (float Lat, float Lon)[][] Areas)
{
    /// <summary>Everywhere else.</summary>
    public static readonly GroundType Soil = new("Soil", 0.35f, 200, 1, true, []);
}

public sealed record SeaWall(float Latitude, float West, float East);

/// <summary>Shapes given as points. They cannot cross the date line.</summary>
public static class Outline
{
    public static bool Contains((float Lat, float Lon)[] shore, float lat, float lon)
    {
        bool inside = false;
        for (int a = 0, b = shore.Length - 1; a < shore.Length; b = a++)
        {
            var (p, q) = (shore[a], shore[b]);
            if (p.Lat > lat != q.Lat > lat && lon < (q.Lon - p.Lon) * (lat - p.Lat) / (q.Lat - p.Lat) + p.Lon) inside = !inside;
        }
        return inside;
    }
}
