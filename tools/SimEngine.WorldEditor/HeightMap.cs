using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using SimEngine.Game.Weather;
using WeatherSim.Geography;

namespace SimEngine.WorldEditor;

/// <summary>The finished ground of an installed planet: 768 x 376 squares of <c>terrain.bin.gz</c>, and how much of each the map covered then.</summary>
/// <param name="data">Gzip of height, land, highest point and coast.</param>
[method: JsonConstructor]
public sealed class HeightMap(byte[] data)
{
    private const int Width = PlanetData.Width, Rows = PlanetData.Height, Count = Width * Rows;

    /// <summary>Two unlike coastlines can cover a square almost the same. Rounding alone moves this by 1.</summary>
    private const int Noise = 2;
    private readonly Lazy<Squares> _squares = new(() => Unpack(data));
    private sealed record Squares(short[] Height, byte[] Land, short[] Top, byte[] Coast);

    public byte[] Data { get; } = data;
    internal short[] Height => _squares.Value.Height;
    internal byte[] Land => _squares.Value.Land;
    internal short[] Top => _squares.Value.Top;

    /// <summary>The finished ground hardly ever has the coastline of the map, so only what changed since then counts.</summary>
    internal bool CoastChanged(int square, byte now) => Math.Abs(now - _squares.Value.Coast[square]) > Noise;

    internal static HeightMap Create(byte[] terrain, byte[] coast)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal))
        {
            gzip.Write(terrain);
            gzip.Write(coast);
        }
        var map = new HeightMap(packed.ToArray());
        map.Check("terrain");
        return map;
    }

    internal static byte[] Join(short[] height, byte[] land, short[] top) => [.. MemoryMarshal.AsBytes<short>(height), .. land, .. MemoryMarshal.AsBytes<short>(top)];

    private static Squares Unpack(byte[] data)
    {
        var bytes = new byte[Count * 6];
        using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        gzip.ReadExactly(bytes);
        return new(MemoryMarshal.Cast<byte, short>(bytes.AsSpan(0, Count * 2)).ToArray(), bytes[(Count * 2)..(Count * 3)],
            MemoryMarshal.Cast<byte, short>(bytes.AsSpan(Count * 3, Count * 2)).ToArray(), bytes[(Count * 5)..]);
    }

    internal void Check(string file)
    {
        try
        {
            _ = _squares.Value;
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentNullException)
        {
            throw new InvalidDataException($"{file}: the height map of the planet is damaged.", e);
        }
    }

    /// <summary>Average height of the land in a cell, or null if there is none.</summary>
    internal int? Average(ClimateCell cell, int columns)
    {
        double half = 180d / columns, lat = cell.LatitudeE6 / 1e6, lon = cell.LongitudeE6 / 1e6;
        int south = Math.Max(0, (int)((lat - half + 90) * Rows / 180)), north = Math.Min(Rows - 1, (int)((lat + half + 90) * Rows / 180)),
            west = (int)((lon - half + 540) * Width / 360), east = (int)((lon + half + 540) * Width / 360);
        long sum = 0, count = 0;
        for (var y = south; y <= north; y++)
        for (var x = west; x <= east; x++)
            if (y * Width + x % Width is var i && Land[i] >= 128)
            {
                sum += Height[i];
                count++;
            }
        return count == 0 ? null : (int)(sum / count);
    }
}
