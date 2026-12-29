using System.Globalization;
using System.IO.Compression;

namespace SimEngine.Game.Worlds;

/// <summary>Residents in kilometre cells, independent of settlement labels and province state.</summary>
public sealed class PopulationGrid
{
    private readonly Dictionary<(int East, int North), int> _cells = [];
    public int Year { get; }
    public WorldPopulationTiles? Tiles { get; }
    /// <summary>Regional EPSG:3035 cells only. World-scale grids use compressed Tiles instead.</summary>
    public IReadOnlyDictionary<(int East, int North), int> Cells { get; }

    private PopulationGrid(int year, WorldPopulationTiles? tiles = null)
    {
        Year = year;
        Tiles = tiles;
        Cells = _cells.AsReadOnly();
    }

    internal static PopulationGrid Load(string path)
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
        if (reader.ReadLine()?.Split(',') is not ["EPSG:3035", "1000", var date] ||
            !Number(date, out var year) || year is < 1 or > 9999)
            throw new InvalidDataException($"{path}: expected EPSG:3035,1000,year.");
        var grid = new PopulationGrid(year);
        while (reader.ReadLine() is { } line)
        {
            if (line.Split(',') is not [var x, var y, var total] ||
                !Number(x, out var east) || !Number(y, out var north) ||
                !Number(total, out var count) || count == 0 || !grid._cells.TryAdd((east, north), count))
                throw new InvalidDataException($"{path}: invalid or duplicate population cell: {line}");
        }
        if (grid.Cells.Count == 0) throw new InvalidDataException($"{path}: empty population grid.");
        return grid;

        static bool Number(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public int? ResidentsAt(double longitude, double latitude)
    {
        if (Tiles != null) return Tiles.ResidentsAt(longitude, latitude);
        var (east, north) = Project(longitude, latitude);
        return _cells.TryGetValue(((int)Math.Floor(east), (int)Math.Floor(north)), out var count) ? count : null;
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

    public static (double East, double North) Project(double longitude, double latitude)
    {
        var sin = Q(Math.Sin(latitude * Math.PI / 180)) / Pole;
        var cos = Math.Sqrt(1 - sin * sin);
        var (s, c) = Math.SinCos((longitude - 10) * Math.PI / 180);
        var b = Radius * Math.Sqrt(2 / (1 + SinOrigin * sin + CosOrigin * cos * c));
        return (4321 + b * Scale * cos * s, 3210 + b / Scale * (CosOrigin * sin - SinOrigin * cos * c));
    }
}
