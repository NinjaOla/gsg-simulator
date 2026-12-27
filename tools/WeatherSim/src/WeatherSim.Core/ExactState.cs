using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using WeatherSim.Layers;

namespace WeatherSim;

/// <summary>
/// Writes a running world to a stream to the last digit, storms and quakes included, so that it goes on exactly as it would have. For saved games.
/// <see cref="World.Save(string)"/> is for starting worlds: four times smaller, but rounded.
///
/// Finds the arrays in <see cref="World"/> by itself, so new ones are saved without any work. The options and the terrain are not saved: load into a
/// simulation made with the same ones.
/// </summary>
static class ExactState
{
    const int Mark = 0x57534531;    // "WSE1"

    /// <summary>Rebuilt before use every hour, or handled below.</summary>
    static readonly HashSet<string> Skip = [nameof(World.Work), nameof(World.RowSums), nameof(World.Terrain), nameof(World.Climate)];

    static IEnumerable<Array> Arrays(World w)
    {
        foreach (var field in typeof(World).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (Skip.Contains(field.Name)) continue;
            if (field.GetValue(w) is float[][] many) foreach (var one in many) yield return one;
            else if (field.GetValue(w) is Array a) yield return a;
        }
        foreach (var a in w.Climate.All) yield return a;
        yield return w.Climate.Monsoon;
    }

    static Span<byte> Bytes(Array a) => a switch
    {
        float[] x => MemoryMarshal.AsBytes(x.AsSpan()), double[] x => MemoryMarshal.AsBytes(x.AsSpan()),
        bool[] x => MemoryMarshal.AsBytes(x.AsSpan()), byte[] x => x,
        _ => throw new NotSupportedException($"World holds a {a.GetType().Name}, which {nameof(ExactState)} cannot save yet."),
    };

    /// <summary>First bytes together, then second bytes, ...: neighbouring numbers begin alike, so this packs much better.</summary>
    static void Write(BinaryWriter to, Array a)
    {
        var from = Bytes(a); int size = a.Length == 0 ? 1 : from.Length / a.Length; var split = new byte[from.Length];
        for (int b = 0, n = 0; b < size; b++) for (int i = b; i < from.Length; i += size) split[n++] = from[i];
        to.Write(from.Length); to.Write(split);
    }

    static void Read(BinaryReader from, Array a)
    {
        var to = Bytes(a); int size = a.Length == 0 ? 1 : to.Length / a.Length;
        if (from.ReadInt32() != to.Length) throw new InvalidDataException("The saved world has a different grid or terrain.");
        var split = new byte[to.Length]; from.BaseStream.ReadExactly(split);
        for (int b = 0, n = 0; b < size; b++) for (int i = b; i < to.Length; i += size) to[i] = split[n++];
    }

    public static void Save(World w, Stream stream)
    {
        using var to = new BinaryWriter(new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true), Encoding.UTF8);
        to.Write(Mark); to.Write(w.Clock.Now.Ticks); to.Write(w.Options.Seed); to.Write(w.Spin); to.Write(w.AshInAir); to.Write(w.Climate.DaysRecorded);
        to.Write(w.SumHours); to.Write(w.WindSteps); to.Write(w.DryAir); to.Write(w.HurricanesBorn); to.Write(w.HurricaneYear);
        foreach (var a in Arrays(w)) Write(to, a);

        to.Write(w.Hurricanes.Count);
        foreach (var s in w.Hurricanes)
        {
            to.Write(s.Name); to.Write(s.Basin); to.Write(s.Hours); to.Write(s.OverLand);
            foreach (float x in (ReadOnlySpan<float>)[s.Lat, s.Lon, s.Wind, s.Peak, s.MoveEast, s.MoveNorth, s.Shear, s.Sea, s.Humidity]) to.Write(x);
            to.Write(s.Track.Count);
            foreach (var (lat, lon, wind) in s.Track) { to.Write(lat); to.Write(lon); to.Write(wind); }
        }
        to.Write(w.Eruptions.Count);
        foreach (var e in w.Eruptions) { to.Write(e.Volcano); to.Write(e.Zone); to.Write(e.Lat); to.Write(e.Lon); to.Write(e.Size); to.Write(e.Hour); }
        to.Write(w.Quakes.Count);
        foreach (var q in w.Quakes)
        {
            to.Write(q.Zone); to.Write(q.Lat); to.Write(q.Lon); to.Write(q.Size); to.Write(q.Depth); to.Write(q.Hour);
            to.Write(q.Tsunami != null); to.Write(q.Tsunami != null && w.Tsunamis.Contains(q.Tsunami));
            if (q.Tsunami is not { } t) continue;
            to.Write(t.Start); to.Write(t.LastHour); Write(to, t.Hours); Write(to, t.AtSea); to.Write(t.Coasts.Count);
            foreach (var c in t.Coasts) { to.Write(c.X); to.Write(c.Y); to.Write(c.Lat); to.Write(c.Lon); to.Write(c.Height); to.Write(c.Hours); }
        }
        to.Write(Mark);
    }

    public static void Load(World w, Stream stream)
    {
        try
        {
            using var from = new BinaryReader(new BrotliStream(stream, CompressionMode.Decompress, leaveOpen: true), Encoding.UTF8);
            if (from.ReadInt32() != Mark) throw new InvalidDataException("This is not an exact WeatherSim world.");
            w.Clock.Now = new DateTime(from.ReadInt64(), DateTimeKind.Utc);
            if (from.ReadInt32() != w.Options.Seed) throw new InvalidDataException("The saved world has a different seed.");
            w.Spin = from.ReadSingle(); w.AshInAir = from.ReadBoolean(); w.Climate.DaysRecorded = from.ReadInt32();
            w.SumHours = from.ReadInt32(); w.WindSteps = from.ReadInt32(); w.DryAir = from.ReadDouble(); w.HurricanesBorn = from.ReadInt32(); w.HurricaneYear = from.ReadInt32();
            foreach (var a in Arrays(w)) Read(from, a);

            w.SettleGround();
            w.Hurricanes.Clear(); w.Eruptions.Clear(); w.Quakes.Clear(); w.Tsunamis.Clear();
            for (int n = from.ReadInt32(); n > 0; n--)
            {
                var s = new Hurricane { Size = w.Size, Name = from.ReadString(), Basin = from.ReadString(), Hours = from.ReadInt32(), OverLand = from.ReadBoolean(),
                    Lat = from.ReadSingle(), Lon = from.ReadSingle(), Wind = from.ReadSingle(), Peak = from.ReadSingle(), MoveEast = from.ReadSingle(),
                    MoveNorth = from.ReadSingle(), Shear = from.ReadSingle(), Sea = from.ReadSingle(), Humidity = from.ReadSingle() };
                for (int k = from.ReadInt32(); k > 0; k--) s.Track.Add((from.ReadSingle(), from.ReadSingle(), from.ReadSingle()));
                w.Hurricanes.Add(s);
            }
            for (int n = from.ReadInt32(); n > 0; n--)
                w.Eruptions.Add(new(from.ReadString(), from.ReadString(), from.ReadSingle(), from.ReadSingle(), from.ReadInt32(), from.ReadInt64()));
            for (int n = from.ReadInt32(); n > 0; n--)
            {
                var q = new Quake(from.ReadString(), from.ReadSingle(), from.ReadSingle(), from.ReadSingle(), from.ReadSingle(), from.ReadInt64());
                w.Quakes.Add(q);
                bool made = from.ReadBoolean(), under = from.ReadBoolean();
                if (!made) continue;
                var t = new Tsunami { Quake = q, Start = from.ReadDouble(), LastHour = from.ReadSingle() };
                Read(from, t.Hours); Read(from, t.AtSea); var coasts = new List<TsunamiCoast>();
                for (int k = from.ReadInt32(); k > 0; k--) coasts.Add(new(from.ReadInt32(), from.ReadInt32(), from.ReadSingle(), from.ReadSingle(), from.ReadSingle(), from.ReadSingle()));
                t.Coasts = coasts; q.Tsunami = t; if (under) w.Tsunamis.Add(t);
            }
            if (from.ReadInt32() != Mark) throw new InvalidDataException("The saved world is damaged.");
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidOperationException or FormatException or ArgumentException) { throw new InvalidDataException("The saved world is damaged.", e); }
    }
}
