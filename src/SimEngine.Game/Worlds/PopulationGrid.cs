using System.Globalization;
using System.IO.Compression;
using NetTopologySuite.Algorithm.Locate;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace SimEngine.Game.Worlds;

public readonly record struct PopulationAssignment(int SourceEast, int SourceNorth, int Residents,
    uint ProvinceId, double EastKm, double NorthKm);

/// <summary>Residents in kilometre cells, independent of settlement labels and province state.</summary>
public sealed class PopulationGrid
{
    private readonly Dictionary<(int East, int North), int> _cells = [];
    public int Year { get; }
    public WorldPopulationTiles? Tiles { get; }
    /// <summary>Regional EPSG:3035 cells only. World-scale grids use compressed Tiles instead.</summary>
    public IReadOnlyDictionary<(int East, int North), int> Cells { get; }
    public IReadOnlyList<PopulationAssignment> Assignments { get; private set; } = [];

    private PopulationGrid(int year, WorldPopulationTiles? tiles = null)
    {
        Year = year;
        Tiles = tiles;
        Cells = _cells.AsReadOnly();
    }

    public static PopulationGrid Load(string path)
    {
        using var file = File.OpenRead(path);
        if (path.EndsWith(".state", StringComparison.OrdinalIgnoreCase))
        {
            using var binary = new BinaryReader(file);
            var magic = binary.ReadBytes(4);
            var epoch = binary.ReadUInt16();
            if (!magic.AsSpan().SequenceEqual("WP1K"u8) || epoch is < 1 or > 9999)
                throw new InvalidDataException($"{path}: invalid WorldPop header.");
            return new PopulationGrid(epoch, new WorldPopulationTiles(binary));
        }
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        var header = reader.ReadLine()?.Split(',');
        if (header is not (["EPSG:3035", "1000", _] or ["EPSG:3035", "1000", _, "assigned-v1"]) ||
            !Number(header[2], out var year) || year is < 1 or > 9999)
            throw new InvalidDataException($"{path}: expected EPSG:3035,1000,year.");
        var grid = new PopulationGrid(year);
        List<PopulationAssignment>? assignments = header.Length == 4 ? [] : null;
        var sources = new HashSet<(int, int)>();
        while (reader.ReadLine() is { } line)
        {
            var row = line.Split(',');
            if (row is not [var x, var y, var total, ..] ||
                !Number(x, out var east) || !Number(y, out var north) ||
                !Number(total, out var count) || count == 0)
                throw new InvalidDataException($"{path}: invalid population cell: {line}");
            if (assignments == null)
            {
                if (row.Length != 3 || !grid._cells.TryAdd((east, north), count))
                    throw new InvalidDataException($"{path}: invalid or duplicate population cell: {line}");
                continue;
            }
            var anchorX = east + 0.5;
            var anchorY = north + 0.5;
            if (row.Length is not (4 or 6) || !uint.TryParse(row[3], NumberStyles.None, CultureInfo.InvariantCulture, out var province) ||
                province == 0 || !sources.Add((east, north)) ||
                (row.Length == 6 && (!Coordinate(row[4], out anchorX) || !Coordinate(row[5], out anchorY))))
                throw new InvalidDataException($"{path}: invalid or duplicate population cell: {line}");
            assignments.Add(new(east, north, count, province, anchorX, anchorY));
            var target = (checked((int)anchorX), checked((int)anchorY));
            grid._cells[target] = checked(grid._cells.GetValueOrDefault(target) + count);
        }
        if (assignments != null)
            grid.Assignments = assignments.AsReadOnly();
        if (grid.Cells.Count == 0) throw new InvalidDataException($"{path}: empty population grid.");
        return grid;

        static bool Number(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

        static bool Coordinate(string text, out double value) =>
            double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
            value is >= 0 and < int.MaxValue;
    }

    internal void ValidateAssignments(string path, string landPath, string mapPath)
    {
        if (Assignments.Count == 0)
            return;
        var reader = new GeoJsonReader();
        var land = new IndexedPointInAreaLocator(reader.Read<Geometry>(File.ReadAllText(landPath)));
        var provinces = reader.Read<FeatureCollection>(File.ReadAllText(mapPath))
            .ToDictionary(f => Convert.ToUInt32(f.Attributes["province_id"], CultureInfo.InvariantCulture),
                f => new IndexedPointInAreaLocator(f.Geometry));
        foreach (var cell in Assignments)
        {
            var (lon, lat) = Unproject(cell.EastKm, cell.NorthKm);
            var point = new Coordinate(lon, lat);
            if (!provinces.TryGetValue(cell.ProvinceId, out var province) ||
                land.Locate(point) == Location.Exterior || province.Locate(point) == Location.Exterior)
                throw new InvalidDataException($"{path}: invalid land or province at {cell.SourceEast},{cell.SourceNorth}.");
        }
    }

    public int? ResidentsAt(double longitude, double latitude)
    {
        if (Tiles != null) return Tiles.ResidentsAt(longitude, latitude);
        var (east, north) = Project(longitude, latitude);
        return _cells.TryGetValue(((int)Math.Floor(east), (int)Math.Floor(north)), out var count) ? count : null;
    }

    internal void ValidateNewSquares(IEnumerable<(int East, int North)> squares, string landPath)
    {
        IndexedPointInAreaLocator? land = null;
        foreach (var (east, north) in squares)
        {
            land ??= new(new GeoJsonReader().Read<Geometry>(File.ReadAllText(landPath)));
            var (lon, lat) = Unproject(east + 0.5, north + 0.5);
            if (_cells.ContainsKey((east, north)) || land.Locate(new Coordinate(lon, lat)) == Location.Exterior)
                throw new InvalidDataException($"Invalid new population square at {east},{north}.");
        }
    }

    // ETRS89 / LAEA Europe (EPSG:3035), GRS80 ellipsoid. Keep the source grid
    // in kilometres so rendering and picking use the same southwest cell origin.
    private const double A = 6378.137;
    private const double E2 = 0.00669438002290;
    private const double Origin = 52 * Math.PI / 180;
    private static readonly double Pole = Q(1);
    private static readonly double Radius = A * Math.Sqrt(Pole / 2);
    private static readonly double SinOrigin = Q(Math.Sin(Origin)) / Pole;
    private static readonly double CosOrigin = Math.Sqrt(1 - SinOrigin * SinOrigin);
    private static readonly double Scale = A * Math.Cos(Origin) /
        (Math.Sqrt(1 - E2 * Math.Pow(Math.Sin(Origin), 2)) * Radius * CosOrigin);

    private static double Q(double sin) =>
        (1 - E2) * (sin / (1 - E2 * sin * sin) + Math.Atanh(Math.Sqrt(E2) * sin) / Math.Sqrt(E2));

    /// <summary>Longitude and latitude of a regional EPSG:3035 kilometre cell's centre.</summary>
    public static (double Longitude, double Latitude) CellCentre(int east, int north) =>
        Unproject(east + 0.5, north + 0.5);

    /// <summary>Convert regional EPSG:3035 kilometre coordinates to longitude and latitude.</summary>
    public static (double Longitude, double Latitude) Unproject(double east, double north)
    {
        var x = (east - 4321) / Scale;
        var y = (north - 3210) * Scale;
        var rho = Math.Sqrt(x * x + y * y);
        if (rho == 0)
            return (10, 52);
        if (!double.IsFinite(rho) || rho > 2 * Radius)
            throw new ArgumentOutOfRangeException(nameof(east), "Cell outside the projection disk.");
        var (sin, cos) = Math.SinCos(2 * Math.Asin(rho / (2 * Radius)));
        var longitude = Math.Atan2(x * sin, rho * CosOrigin * cos - y * SinOrigin * sin);
        var q = Pole * (cos * SinOrigin + y * sin * CosOrigin / rho);

        // Invert authalic latitude in sin(latitude), using the derivative of Q.
        var s = q / Pole;
        for (var i = 0; i < 4; i++)
        {
            var d = 1 - E2 * s * s;
            s += (q - Q(s)) * d * d / (2 * (1 - E2));
        }
        return (10 + longitude * 180 / Math.PI, Math.Asin(Math.Clamp(s, -1, 1)) * 180 / Math.PI);
    }

    public static (double East, double North) Project(double longitude, double latitude)
    {
        var sin = Q(Math.Sin(latitude * Math.PI / 180)) / Pole;
        var cos = Math.Sqrt(1 - sin * sin);
        var (s, c) = Math.SinCos((longitude - 10) * Math.PI / 180);
        var b = Radius * Math.Sqrt(2 / (1 + SinOrigin * sin + CosOrigin * cos * c));
        return (4321 + b * Scale * cos * s, 3210 + b / Scale * (CosOrigin * sin - SinOrigin * cos * c));
    }
}
