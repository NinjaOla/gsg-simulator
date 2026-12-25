using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using WeatherSim.Geography;

namespace WeatherSim.Maps;

public sealed record MapStorm(string Name, float Lat, float Lon, float Wind, float Peak, float Pressure, int Category, float Days, float Speed, bool OverLand, float[][] Track);
public sealed record MapQuake(float Lat, float Lon, float Size, float Depth, long Hours, string Zone, bool Tsunami);
public sealed record MapEruption(string Name, float Lat, float Lon, int Size, long Hours, bool Blowing);

/// <summary>What goes with the numbers in a frame. The browser reads the same JSON.</summary>
public sealed record MapHeader
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public int Nx { get; init; }
    public int Ny { get; init; }
    public int Sub { get; init; }
    public DateTime Time { get; init; }
    public string Layer { get; init; } = "";
    /// <summary>The numbers in the frame are the values times this.</summary>
    public float Scale { get; init; } = 1;
    /// <summary>"air" in cm/s or "sea" in mm/s.</summary>
    public string Flow { get; init; } = "air";
    /// <summary>Latitude where the sun is overhead, degrees.</summary>
    public float Declination { get; init; }
    public float MeanTemperature { get; init; }
    public float MeanRain { get; init; }
    public int ClimateDays { get; init; }
    public MapStorm[] Storms { get; init; } = [];
    public MapQuake[] Quakes { get; init; } = [];
    public MapEruption[] Eruptions { get; init; } = [];
    /// <summary>Coasts in the path of a tsunami: x and y of the subcell, height in cm, hours to go (negative = the wave has been there).</summary>
    public int[][] Coasts { get; init; } = [];
    /// <summary>Where the first wave of a tsunami is now: x, y, x, y, ...</summary>
    public int[] Front { get; init; } = [];
}

/// <summary>A frame made by <see cref="Frames"/>, read back. Row 0 is the south pole, column 0 is at 180 W.</summary>
public sealed class MapFrame
{
    public const short None = short.MinValue;
    const int LargestFrame = 64 << 20;

    public MapHeader Head { get; }
    /// <summary>The chosen layer, value x scale, per subcell.</summary>
    public short[] Data { get; }
    /// <summary>Sea-level pressure per cell, 0.1 hPa.</summary>
    public short[] Pressure { get; }
    public short[] East { get; }
    public short[] North { get; }
    public int SX => Head.Nx * Head.Sub;
    public int SY => Head.Ny * Head.Sub;
    public MapLayer Layer { get; }

    MapFrame(MapHeader head, ReadOnlySpan<short> all)
    {
        Head = head; Layer = MapLayer.Find(head.Layer) ?? throw new InvalidDataException($"Unknown map layer \"{head.Layer}\".");
        int s = SX * SY, c = head.Nx * head.Ny;
        Data = all[..s].ToArray(); Pressure = all.Slice(s, c).ToArray(); East = all.Slice(s + c, c).ToArray(); North = all.Slice(s + 2 * c, c).ToArray();
    }

    /// <summary>Makes a frame small enough to send often.</summary>
    public static byte[] Pack(ReadOnlySpan<byte> frame)
    {
        var packed = new byte[BrotliEncoder.GetMaxCompressedLength(frame.Length) + 4];
        BinaryPrimitives.WriteInt32LittleEndian(packed, frame.Length);
        if (!BrotliEncoder.TryCompress(frame, packed.AsSpan(4), out int size, quality: 1, window: 20)) throw new InvalidOperationException("Could not compress the map.");
        return packed[..(size + 4)];
    }

    public static MapFrame Unpack(ReadOnlySpan<byte> packed)
    {
        int length = packed.Length < 4 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(packed);
        if (length is <= 0 or > LargestFrame) throw new InvalidDataException("Not a map frame.");
        var frame = new byte[length];
        if (!BrotliDecoder.TryDecompress(packed[4..], frame, out int size) || size != length) throw new InvalidDataException("Damaged map frame.");
        return Decode(frame);
    }

    public static MapFrame Decode(ReadOnlySpan<byte> frame)
    {
        try
        {
            int n = BinaryPrimitives.ReadInt32LittleEndian(frame);
            var head = JsonSerializer.Deserialize<MapHeader>(frame.Slice(4, n), MapHeader.Json) ?? throw new InvalidDataException("Empty map header.");
            var all = MemoryMarshal.Cast<byte, short>(frame[(4 + n)..]);
            if (head.Nx is < 1 or > 4096 || head.Ny is < 2 or > 4096 || head.Sub is < 1 or > 16 || all.Length != head.Nx * head.Ny * (head.Sub * head.Sub + 3))
                throw new InvalidDataException("The map frame has the wrong size.");
            return new(head, all);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or JsonException) { throw new InvalidDataException("Damaged map frame.", e); }
    }

    // --- reading values ---

    public int SubcellX(float lon) => Math.Clamp((int)(((lon + 180) % 360 + 360) % 360 / 360 * SX), 0, SX - 1);
    public int SubcellY(float lat) => Math.Clamp((int)((lat + 90) / 180 * SY), 0, SY - 1);
    /// <summary>The layer's value here, or NaN where it has none.</summary>
    public float Value(float lat, float lon) => Data[SubcellY(lat) * SX + SubcellX(lon)] is var v && v == None ? float.NaN : v / Head.Scale;

    /// <summary>Wind or current in m/s, smooth between cells.</summary>
    public (float East, float North) FlowAt(float lat, float lon)
    {
        int nx = Head.Nx, ny = Head.Ny; float x = (lon + 180) / 360 * nx - 0.5f, y = (lat + 90) / 180 * ny - 0.5f, scale = Head.Flow == "sea" ? 0.001f : 0.01f;
        int i = (int)MathF.Floor(x), j = Math.Clamp((int)MathF.Floor(y), 0, ny - 2); float a = x - i, b = Math.Clamp(y - j, 0, 1);
        int l = (i % nx + nx) % nx, r = (l + 1) % nx;
        float Mix(short[] f) => scale * ((f[j * nx + l] * (1 - a) + f[j * nx + r] * a) * (1 - b) + (f[(j + 1) * nx + l] * (1 - a) + f[(j + 1) * nx + r] * a) * b);
        return (Mix(East), Mix(North));
    }

    static readonly string[] MonsoonNames = ["No monsoon", "Wet summer, dry winter", "Monsoon"];
    static string Ago(long h) => h < 1 ? "just now" : h < 48 ? $"{h} h ago" : $"{Math.Round(h / 24.0)} days ago";

    /// <summary>One line about this spot: the storm, eruption, quake or tsunami within <paramref name="near"/> degrees if the layer shows them, and the layer's value.</summary>
    public string Describe(float lat, float lon, float near = 2)
    {
        float n = Value(lat, lon); string layer = Layer.Id;
        float Far(float a, float o) { float d = MathF.Abs(Globe.Wrap(o - lon)), y = a - lat; d *= MathF.Cos(lat * MathF.PI / 180); return MathF.Sqrt(d * d + y * y); }
        T? Best<T>(IEnumerable<T> list, Func<T, float> far) where T : class => list.Select(x => (Item: x, Far: far(x))).Where(x => x.Far < near).OrderBy(x => x.Far).FirstOrDefault().Item;
        if (layer is "quake" or "ash")
        {
            if (Best(Head.Eruptions, e => Far(e.Lat, e.Lon)) is { } e) return $"{e.Name}: eruption of size {e.Size}, {Ago(e.Hours)}";
            if (layer == "quake")
            {
                if (Best(Head.Quakes, q => Far(q.Lat, q.Lon)) is { } q) return FormattableString.Invariant($"Magnitude {q.Size:F1}, {q.Depth:F0} km deep, {Ago(q.Hours)}{(q.Tsunami ? ", with a tsunami" : "")}");
                if (Best(Head.Coasts, c => Far((c[1] + 0.5f) / SY * 180 - 90, (c[0] + 0.5f) / SX * 360 - 180)) is { } c)
                    return FormattableString.Invariant($"Tsunami {c[2] / 100f:F1} m, {(c[3] < 0 ? "has arrived" : c[3] < 1 ? "within the hour" : $"in {c[3]} h")}");
                return !(n >= 0.02f) ? "No tsunami" : FormattableString.Invariant($"Tsunami {n:F2} m in open water");
            }
        }
        string text = float.IsNaN(n) ? layer == "height" ? "Sea" : "Land" : layer == "monsoon" ? MonsoonNames[Math.Clamp((int)n, 0, 2)]
            : layer == "rain" ? n == 0 ? "Dry" : FormattableString.Invariant($"{MathF.Abs(n):F2} mm/h {(n < 0 ? "snow" : "rain")}")
            : (n * Layer.Factor).ToString("F" + Layer.Digits, System.Globalization.CultureInfo.InvariantCulture) + " " + Layer.Unit;
        if (!Layer.Slow && Best(Head.Storms, s => Far(s.Lat, s.Lon)) is { } storm)
            text = FormattableString.Invariant($"{storm.Name}: {(storm.Category > 0 ? "hurricane, category " + storm.Category : "tropical storm")}, {storm.Wind:F0} m/s, {storm.Pressure:F0} hPa, {storm.Days:F0} days old. {text}");
        return text;
    }
}

/// <summary>Which 50 km subcells are land, for coastlines. Part of the program, so it needs no simulation.</summary>
public static class MapGround
{
    static readonly Lazy<bool[]> Mask = new(() =>
    {
        var ground = new Terrain(new SimOptions()); int sx = Grid.SphereGrid.NX * Grid.SphereGrid.Sub, sy = Grid.SphereGrid.NY * Grid.SphereGrid.Sub;
        var land = new bool[sx * sy];
        for (int y = 0; y < sy; y++) for (int x = 0; x < sx; x++) land[y * sx + x] = ground.TileIsLand[ground.TileAt(x, y)];
        return land;
    });
    /// <summary>768 x 376, from 180 W and the south pole. The same on every grid size.</summary>
    public static bool[] Land => Mask.Value;
}
