using WeatherSim.Geography;
using WeatherSim.Layers;

namespace WeatherSim.Maps;

/// <summary>What to draw on top of a layer. Like in the browser, slow maps never get night, pressure lines or storms.</summary>
public sealed record MapLook
{
    public bool Night { get; init; } = true;
    public bool PressureLines { get; init; } = true;
    public bool Storms { get; init; } = true;
    /// <summary>Plate edges, volcanoes, quakes, tsunamis and eruptions, on the two maps they belong to.</summary>
    public bool Below { get; init; } = true;
    public bool Coastline { get; init; } = true;
    /// <summary>The cells of the simulation, without smoothing between them.</summary>
    public bool Cells { get; init; }
    /// <summary>A chosen place: its cell gets a frame.</summary>
    public (float Lat, float Lon)? Place { get; init; }
    /// <summary>Longitude of the left edge: -180 for a flat map, 0 for a globe whose texture starts at Greenwich.</summary>
    public float West { get; init; } = -180;
    /// <summary>Degrees from the left edge to the right one. Less than 360 shows a part of the world.</summary>
    public float Span { get; init; } = 360;
    public float South { get; init; } = -90;
    public float North { get; init; } = 90;
    /// <summary>Width of the lines, 1 = 0.18 degrees or a pixel, whichever is more.</summary>
    public float LineWidth { get; init; } = 1;
}

public enum MapSignKind { High, Low, Storm }
/// <summary>A letter or number to write on the map. The painter leaves text to its caller.</summary>
public readonly record struct MapSign(MapSignKind Kind, string Text, float Lat, float Lon);

/// <summary>Turns a <see cref="MapFrame"/> into a picture: latitude down from <see cref="MapLook.North"/>, longitude right from <see cref="MapLook.West"/>.</summary>
public sealed class MapPainter
{
    /// <summary>Ground and sea under layers that are partly transparent.</summary>
    static readonly MapColor LandTint = new(244, 246, 242), SeaTint = new(205, 220, 230), Ink = MapColor.Hex("#14293d"), Red = MapColor.Hex("#b8382a"),
        NightTint = new(12, 24, 48), White = new(255, 255, 255);

    readonly int _w, _h; readonly MapColor[] _to; readonly byte[] _mask; readonly bool _wide;
    byte[]? _coast; (float, float, float, float, float) _coastView;
    float _west, _span, _north, _tall, _line;

    public int Width => _w;
    public int Height => _h;
    public MapColor[] Pixels => _to;

    readonly PlanetData _planet;

    /// <param name="planet">Whose coasts, plates and volcanoes to draw. Must be the one the maps come from. Null = Earth.</param>
    public MapPainter(int width, int height, PlanetData? planet = null)
    {
        _planet = planet ?? PlanetData.Earth;
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 16); ArgumentOutOfRangeException.ThrowIfLessThan(height, 8);
        _w = width; _h = height; _to = new MapColor[width * height]; _mask = new byte[width * height]; _wide = width >= 512;
    }

    /// <summary>Paints into <see cref="Pixels"/> and returns what should be written on it.</summary>
    public List<MapSign> Paint(MapFrame frame, MapLook look)
    {
        if (!(look.Span is > 0 and <= 360 && look.South >= -90 && look.North <= 90 && look.South < look.North)) throw new ArgumentException("The map shows no part of the world.", nameof(look));
        _west = look.West; _span = look.Span; _north = look.North; _tall = look.North - look.South; _line = look.LineWidth; var layer = frame.Layer; var signs = new List<MapSign>();
        Fill(frame, look);
        if (look.Night && !layer.Slow && layer.Id != "sun") Shade(frame.Head);
        if (look.Coastline) Coast(frame);
        if (look.Cells && _w * 360 / _span >= 2 * frame.Head.Nx) CellLines(frame.Head);
        if (look.PressureLines && !layer.Slow) Isobars(frame, signs);
        if (look.Storms) Storms(frame, signs);
        if (look.Below && layer.Id is "quake" or "ash") Below(frame);
        if (look.Place is { } p) Frame(frame.Head, p.Lat, p.Lon);
        return signs;
    }

    // --- fields ---

    void Fill(MapFrame frame, MapLook look)
    {
        int sx = frame.SX, sy = frame.SY; float scale = frame.Head.Scale; var layer = frame.Layer; var data = frame.Data; var land = _planet.LandMask;
        if (land.Length != sx * sy) throw new InvalidDataException("The map has other subcells than the ground.");
        var colors = new MapColor[sx * sy];
        layer.Color(0);                                             // builds the table before the threads need it
        Parallel.For(0, sy, y => { for (int x = 0; x < sx; x++) { int s = y * sx + x; colors[s] = data[s] == MapFrame.None ? default : layer.Color(data[s] / scale); } });
        int many = Math.Max(1, (int)MathF.Ceiling(sx * _span / 360 / _w)), high = Math.Max(1, (int)MathF.Ceiling(sy * _tall / 180 / _h)); bool smooth = !look.Cells;
        Parallel.For(0, _h, row =>
        {
            for (int col = 0; col < _w; col++)
            {
                float r = 0, g = 0, b = 0;
                for (int v = 0; v < high; v++)
                    for (int u = 0; u < many; u++)
                    {
                        // Subcell coordinates of this sample; whole numbers are the middle of a subcell
                        float x = (LonOf(col + (u + 0.5f) / many) + 180) / 360 * sx - 0.5f, y = (LatOf(row + (v + 0.5f) / high) + 90) / 180 * sy - 0.5f;
                        int i = (int)MathF.Floor(x + 0.5f), j = Math.Clamp((int)MathF.Floor(y + 0.5f), 0, sy - 1); i = (i % sx + sx) % sx;
                        var below = land[j * sx + i] ? LandTint : SeaTint; float pr, pg, pb, pa;
                        if (smooth && many == 1 && high == 1)
                        {
                            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y); float a = x - x0, c = y - y0;
                            int l = (x0 % sx + sx) % sx, e = (l + 1) % sx, s = Math.Clamp(y0, 0, sy - 1), n = Math.Clamp(y0 + 1, 0, sy - 1);
                            (pr, pg, pb, pa) = (0, 0, 0, 0);
                            Add(colors[s * sx + l], (1 - a) * (1 - c)); Add(colors[s * sx + e], a * (1 - c)); Add(colors[n * sx + l], (1 - a) * c); Add(colors[n * sx + e], a * c);
                            void Add(MapColor k, float part) { part *= k.A / 255f; pr += k.R * part; pg += k.G * part; pb += k.B * part; pa += part; }
                        }
                        else { var k = colors[j * sx + i]; pa = k.A / 255f; pr = k.R * pa; pg = k.G * pa; pb = k.B * pa; }
                        r += pr + below.R * (1 - pa); g += pg + below.G * (1 - pa); b += pb + below.B * (1 - pa);
                    }
                float share = 1f / (many * high);
                _to[row * _w + col] = new((byte)(r * share + 0.5f), (byte)(g * share + 0.5f), (byte)(b * share + 0.5f));
            }
        });
    }

    /// <summary>How dark it is here, 0 to 1, in the middle of the hour the frame shows.</summary>
    public static float Darkness(MapHeader head, float lat, float lon)
    {
        const float Rad = MathF.PI / 180; float hour = (float)Layers.SunLayer.Clock(head.Time, head.DayHours) - 0.5f, h = (hour / head.DayHours - 0.5f) * 360 * Rad + lon * Rad, d = head.Declination * Rad;
        return Math.Clamp((0.06f - (MathF.Sin(lat * Rad) * MathF.Sin(d) + MathF.Cos(lat * Rad) * MathF.Cos(d) * MathF.Cos(h))) / 0.22f, 0, 1);
    }

    void Shade(MapHeader head) => Parallel.For(0, _h, row =>
    {
        float lat = LatOf(row + 0.5f);
        for (int col = 0; col < _w; col++)
        {
            float dark = Darkness(head, lat, LonOf(col + 0.5f)); ref var p = ref _to[row * _w + col];
            if (dark > 0) p = (NightTint with { A = (byte)(85 * dark) }).Over(p);
        }
    });

    void Coast(MapFrame frame)
    {
        var view = (_west, _span, _north, _tall, _line);
        if (_coast == null || _coastView != view)
        {
            var land = _planet.LandMask; int sx = frame.SX, sy = frame.SY;
            for (int y = 0; y < sy; y++)
                for (int x = 0; x < sx; x++)
                {
                    bool here = land[y * sx + x]; float west = x * 360f / sx - 180, south = y * 180f / sy - 90, east = west + 360f / sx, north = south + 180f / sy;
                    if (here != land[y * sx + (x + 1) % sx]) Line(south, east, north, east, 0.55f);
                    if (y + 1 < sy && here != land[(y + 1) * sx + x]) Line(north, west, north, east, 0.55f);
                }
            _coast = [.. _mask]; _coastView = view; Array.Clear(_mask);
        }
        Blend(_coast, Ink with { A = 192 });
    }

    void CellLines(MapHeader head)
    {
        for (int row = 0; row < _h; row++)
            for (int col = 0; col < _w; col++)
            {
                float x = (LonOf(col) + 180) / 360 * head.Nx, y = (90 - LatOf(row)) / 180 * head.Ny, nx = head.Nx * _span / 360 / _w, ny = head.Ny * _tall / 180 / _h;
                if (x - MathF.Floor(x) < nx || y - MathF.Floor(y) < ny) { ref var p = ref _to[row * _w + col]; p = (Ink with { A = 70 }).Over(p); }
            }
    }

    // --- pressure ---

    /// <summary>Light smoothing, then a line every 5 hPa, and letters at the highest and lowest places.</summary>
    void Isobars(MapFrame frame, List<MapSign> signs)
    {
        int nx = frame.Head.Nx, ny = frame.Head.Ny; var raw = frame.Pressure; var p = new float[nx * ny];
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = Math.Max(0, j - 1) * nx, b = j * nx, c = Math.Min(ny - 1, j + 1) * nx, l = (i + nx - 1) % nx, r = (i + 1) % nx;
                p[b + i] = (4 * raw[b + i] + 2 * (raw[b + l] + raw[b + r] + raw[a + i] + raw[c + i]) + raw[a + l] + raw[a + r] + raw[c + l] + raw[c + r]) / 160f;
            }
        float Lon(float i) => -180 + (i + 0.5f) * 360 / nx; float Lat(float j) => -90 + (j + 0.5f) * 180 / ny;
        Span<(float X, float Y)> cut = stackalloc (float, float)[4];
        for (int j = 4; j < ny - 5; j++)
            for (int i = 0; i < nx; i++)
            {
                int r = (i + 1) % nx; float a = p[j * nx + i], b = p[j * nx + r], c = p[(j + 1) * nx + r], d = p[(j + 1) * nx + i];
                float lo = MathF.Min(MathF.Min(a, b), MathF.Min(c, d)), hi = MathF.Max(MathF.Max(a, b), MathF.Max(c, d));
                for (float v = MathF.Ceiling(lo / 5) * 5; v <= hi; v += 5)
                {
                    int n = 0;
                    if (a < v != b < v) cut[n++] = (i + (v - a) / (b - a), j);
                    if (b < v != c < v) cut[n++] = (i + 1, j + (v - b) / (c - b));
                    if (d < v != c < v) cut[n++] = (i + (v - d) / (c - d), j + 1);
                    if (a < v != d < v) cut[n++] = (i, j + (v - a) / (d - a));
                    for (int k = 0; k + 1 < n; k += 2) Line(Lat(cut[k].Y), Lon(cut[k].X), Lat(cut[k + 1].Y), Lon(cut[k + 1].X), 0.6f);
                }
            }
        Stamp(Ink with { A = 153 });

        const int R = 7; int edge = Math.Max(12, R);
        for (int j = edge; j < ny - edge; j++)
            for (int i = 0; i < nx; i++)
            {
                float v = p[j * nx + i], sum = 0; bool top = true, low = true;
                for (int y = -R; y <= R && (top || low); y++)
                    for (int x = -R; x <= R; x++) { float w = p[(j + y) * nx + (i + x + nx) % nx]; sum += w; if (w > v) top = false; if (w < v) low = false; }
                if (!top && !low || MathF.Abs(v - sum / ((2 * R + 1) * (2 * R + 1))) <= 4) continue;
                float lat = Lat(j), lon = Lon(i);
                if (signs.TrueForAll(s => MathF.Abs(s.Lat - lat) + MathF.Abs(Globe.Wrap(s.Lon - lon)) > 10)) signs.Add(top ? new(MapSignKind.High, "H", lat, lon) : new(MapSignKind.Low, "L", lat, lon));
            }
    }

    // --- storms ---

    void Storms(MapFrame frame, List<MapSign> signs)
    {
        if (frame.Layer.Id == "hurricane")
        {
            foreach (var b in _planet.HurricaneSeas)
            {
                Dashes(b.South, b.West, b.South, b.East); Dashes(b.North, b.West, b.North, b.East); Dashes(b.South, b.West, b.North, b.West); Dashes(b.South, b.East, b.North, b.East);
            }
            Stamp(Ink with { A = 160 });
        }
        if (frame.Layer.Slow) return;
        foreach (var s in frame.Head.Storms)
        {
            float lat = float.NaN, lon = 0;
            foreach (var p in s.Track) { if (!float.IsNaN(lat)) Line(lat, lon, p[1], p[0], 1.1f); (lat, lon) = (p[1], p[0]); }
            if (!float.IsNaN(lat)) Line(lat, lon, s.Lat, s.Lon, 1.1f);
        }
        Stamp(MapColor.Hex("#5c1238"));
        foreach (var s in frame.Head.Storms) Disc(s.Lat, s.Lon, 1.9f);
        Stamp(White);
        foreach (bool strong in new[] { false, true })
        {
            foreach (var s in frame.Head.Storms) if (s.Category > 0 == strong) Disc(s.Lat, s.Lon, 1.6f);
            Stamp(strong ? Red : MapColor.Hex("#5c7285"));
        }
        foreach (var s in frame.Head.Storms)
        {
            signs.RemoveAll(o => o.Kind == MapSignKind.Low && MathF.Abs(o.Lat - s.Lat) + MathF.Abs(Globe.Wrap(o.Lon - s.Lon)) < 5);
            signs.Add(new(MapSignKind.Storm, s.Category > 0 ? s.Category.ToString(System.Globalization.CultureInfo.InvariantCulture) : "TS", s.Lat, s.Lon));
        }
    }

    // --- below ground ---

    void Below(MapFrame frame)
    {
        var head = frame.Head;
        if (frame.Layer.Id == "quake")
        {
            foreach (bool ring in new[] { false, true })
            {
                foreach (var e in _planet.Edges) if ((e.Zone?.RingOfFire == true) == ring) Line(e.Lat1, e.Lon1, e.Lat2, e.Lon2, 0.9f);
                Stamp(MapColor.Hex(ring ? "#c2412f" : "#7d8b96"));
            }
            foreach (var v in _planet.Volcanoes) Triangle(v.Lat, v.Lon, 0.55f);
            Stamp(MapColor.Hex("#5a504b"));
            foreach (var c in head.Coasts.OrderBy(c => c[2]))
            {
                float r = c[2] >= 100 ? 0.45f : 0.27f, lat = (c[1] + 0.5f) / frame.SY * 180 - 90, lon = (c[0] + 0.5f) / frame.SX * 360 - 180; var tint = frame.Layer.Color(c[2] / 100f);
                Dot(lat, lon, r, tint with { A = c[3] < -1 ? (byte)115 : (byte)255 });
            }
            for (int i = 0; i + 1 < head.Front.Length; i += 2) Disc((head.Front[i + 1] + 0.5f) / frame.SY * 180 - 90, (head.Front[i] + 0.5f) / frame.SX * 360 - 180, 0.25f);
            Stamp(Ink);
            foreach (bool today in new[] { false, true })
            {
                foreach (var q in head.Quakes) if (q.Hours < 24 == today) Ring(q.Lat, q.Lon, 0.4f + MathF.Max(0, q.Size - 5) * 0.55f, today ? 0.4f : 0.2f);
                Stamp(today ? Red : Ink with { A = 160 });
            }
        }
        foreach (var e in head.Eruptions) Triangle(e.Lat, e.Lon, 0.85f + 0.22f * e.Size);
        Stamp(White);
        foreach (bool blowing in new[] { false, true })
        {
            foreach (var e in head.Eruptions) if (e.Blowing == blowing) Triangle(e.Lat, e.Lon, 0.55f + 0.22f * e.Size);
            Stamp(MapColor.Hex(blowing ? "#e0531f" : "#7a4b3a"));
        }
    }

    void Frame(MapHeader head, float lat, float lon)
    {
        float wide = 360f / head.Nx, high = 180f / head.Ny, west = MathF.Floor((Globe.Wrap(lon) + 180) / wide) * wide - 180, south = MathF.Floor(Math.Clamp(lat + 90, 0, 179.99f) / high) * high - 90;
        Line(south, west, south, west + wide, 1); Line(south + high, west, south + high, west + wide, 1); Line(south, west, south + high, west, 1); Line(south, west + wide, south + high, west + wide, 1);
        Stamp(Red);
    }

    // --- strokes: drawn into a mask first, so that lines that cross do not get darker ---

    float LatOf(float row) => _north - row * _tall / _h;
    float LonOf(float col) => _west + col * _span / _w;
    /// <summary>Counted from the middle, so that what sticks out on one side of a partial map stays on that side.</summary>
    float Col(float lon) => (Globe.Wrap(lon - _west - _span / 2) / _span + 0.5f) * _w;
    float Row(float lat) => (_north - lat) / _tall * _h;
    /// <summary>Pixels per degree of latitude.</summary>
    float Degree => _h / _tall;
    /// <summary>Columns to rows. On a globe the columns get closer together toward the poles, so shapes must be drawn wider there.</summary>
    float Narrow(float lat) => MathF.Max(0.12f, MathF.Cos(lat * MathF.PI / 180)) * Degree * _span / _w;

    /// <summary>Where a place is on the picture, 0 to 1 from the left and the top. False if it is not on it.</summary>
    public bool Locate(float lat, float lon, out float x, out float y)
    {
        x = Col(lon) / _w; y = Row(lat) / _h;
        return x is >= 0 and < 1 && y is >= 0 and < 1;
    }

    /// <param name="radius">Half the width, 1 = 0.18 degrees.</param>
    void Line(float lat1, float lon1, float lat2, float lon2, float radius)
    {
        // A line cannot be thinner than a pixel. On a small map it is fainter instead, or lines would hide everything.
        float thin = radius * _line * 0.18f * Degree, r = MathF.Max(0.5f, thin), strength = MathF.Sqrt(MathF.Min(1, thin / 0.5f)), x1 = Col(lon1), x2 = x1 + Across(lon2 - lon1) / _span * _w, y1 = Row(lat1), y2 = Row(lat2), narrow = Narrow(0.5f * (lat1 + lat2));
        float dx = (x2 - x1) * narrow, dy = y2 - y1, len = dx * dx + dy * dy, reach = (r + 1) / narrow;
        int c0 = (int)MathF.Floor(MathF.Min(x1, x2) - reach), c1 = (int)MathF.Ceiling(MathF.Max(x1, x2) + reach), r0 = Math.Max(0, (int)(MathF.Min(y1, y2) - r - 1)), r1 = Math.Min(_h - 1, (int)(MathF.Max(y1, y2) + r + 1));
        for (int y = r0; y <= r1; y++)
            for (int x = c0; x <= c1; x++)
            {
                float px = (x + 0.5f - x1) * narrow, py = y + 0.5f - y1, t = len > 0 ? Math.Clamp((px * dx + py * dy) / len, 0, 1) : 0; px -= t * dx; py -= t * dy;
                Mark(x, y, strength * MathF.Min(1, r + 0.5f - MathF.Sqrt(px * px + py * py)));
            }
    }

    /// <summary>The short way round. A line that ends where the world does keeps its length.</summary>
    static float Across(float degrees) => MathF.Abs(degrees) <= 180 ? degrees : Globe.Wrap(degrees);

    void Dashes(float lat1, float lon1, float lat2, float lon2)
    {
        float length = MathF.Max(MathF.Abs(lat2 - lat1), MathF.Abs(lon2 - lon1));
        for (float s = 0; s < length; s += 2.2f)
        {
            float a = s / length, b = MathF.Min(1, (s + 1.2f) / length);
            Line(lat1 + (lat2 - lat1) * a, lon1 + (lon2 - lon1) * a, lat1 + (lat2 - lat1) * b, lon1 + (lon2 - lon1) * b, 0.7f);
        }
    }

    void Around(float lat, float lon, float radius, Func<float, float, float> inside)
    {
        float r = MathF.Max(_wide ? 1 : 0.6f, radius * Degree), narrow = Narrow(lat), cx = Col(lon), cy = Row(lat), reach = (r + 2) / narrow;
        for (int y = Math.Max(0, (int)(cy - r - 2)); y <= Math.Min(_h - 1, (int)(cy + r + 2)); y++)
            for (int x = (int)MathF.Floor(cx - reach); x <= cx + reach; x++) Mark(x, y, inside((x + 0.5f - cx) * narrow / r, (y + 0.5f - cy) / r) * r + 0.5f);
    }
    /// <summary>Radius in degrees.</summary>
    void Disc(float lat, float lon, float radius) => Around(lat, lon, radius, (x, y) => 1 - MathF.Sqrt(x * x + y * y));
    void Ring(float lat, float lon, float radius, float thick) => Around(lat, lon, radius + thick, (x, y) => { float d = MathF.Sqrt(x * x + y * y); return MathF.Min(1 - d, d - radius / (radius + thick)); });
    void Triangle(float lat, float lon, float radius) => Around(lat, lon, radius, (x, y) => MathF.Min(0.8f - y, (y + 1 - 1.8f * MathF.Abs(x)) * 0.486f));
    void Dot(float lat, float lon, float radius, MapColor color) { Disc(lat, lon, radius); int r = (int)((MathF.Max(1, radius * Degree) + 3)); Stamp(color, (int)Row(lat) - r, (int)Row(lat) + r); }

    void Mark(int x, int y, float cover)
    {
        if (cover <= 0) return;
        if ((uint)x >= (uint)_w) { if (_span < 360) return; x = (x % _w + _w) % _w; }
        ref byte m = ref _mask[y * _w + x]; m = Math.Max(m, (byte)(255 * MathF.Min(1, cover)));
    }

    void Stamp(MapColor color, int first = 0, int last = int.MaxValue)
    {
        first = Math.Max(0, first); int count = Math.Min(_h - 1, last) - first + 1; if (count <= 0) return;
        Blend(_mask, color, first, count); Array.Clear(_mask, first * _w, count * _w);
    }

    void Blend(byte[] mask, MapColor color, int first = 0, int? count = null)
    {
        for (int k = first * _w, end = k + (count ?? _h) * _w; k < end; k++)
        {
            if (mask[k] == 0) continue;
            ref var p = ref _to[k]; p = (color with { A = (byte)(color.A * mask[k] / 255) }).Over(p);
        }
    }
}
