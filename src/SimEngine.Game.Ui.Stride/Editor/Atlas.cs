using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;
using Stride.Core.Mathematics;
using Stride.Graphics;

namespace SimEngine.Game.Ui.Stride;

internal enum PaintTool { World, Land, Ocean, States, Countries, Climate, Weather, Effects, Stations, Preview }

internal sealed class Atlas : IDisposable
{
    private const int Width = 1440;
    private const int Height = Width / 2;
    private readonly int[] _states = new int[Width * Height];
    private readonly int[] _cells = new int[Width * Height];
    private readonly Color[] _pixels = new Color[Width * Height];
    private readonly List<double>[] _rows = Enumerable.Range(0, Height).Select(_ => new List<double>()).ToArray();
    private readonly List<int> _touched = [];
    private ImmutableArray<StateShape> _lastStates;
    private static readonly Color Water = new(20, 57, 93);
    private static readonly Color[] Palette =
    [
        new(104, 183, 147), new(241, 184, 108), new(160, 143, 208), new(234, 133, 123),
        new(107, 177, 211), new(197, 209, 126), new(198, 153, 179),
    ];

    public Texture Texture { get; }
    public Atlas(GraphicsDevice device) =>
        Texture = Texture.New2D(device, Width, Height, PixelFormat.R8G8B8A8_UNorm_SRgb);

    public void Dispose() => Texture.Dispose();

    public static int Pixel(double lon, double lat) =>
        Math.Clamp((int)((90 - lat) * Height / 180), 0, Height - 1) * Width +
        (int)((lon + 360) * Width / 360) % Width;

    public int StateAt(double lon, double lat) => _states[Pixel(lon, lat)];
    public int CellAt(double lon, double lat) => _cells[Pixel(lon, lat)];

    public void Redraw(WorldProject project, Scenario scenario, PaintTool tool, int selected,
        int layer, EnvironmentModel? preview, bool flat)
    {
        if (project.States != _lastStates)
        {
            Array.Fill(_states, -1);
            for (var i = 0; i < project.States.Length; i++)
                if (project.States[i].Shape is { } shape)
                    Rasterize(shape, (start, count) => Array.Fill(_states, i, start, count));
            _lastStates = project.States;
        }
        Array.Fill(_cells, -1);
        var colors = project.States.Select(s => Palette[(s.Id - 1) % Palette.Length]).ToArray();
        if (tool == PaintTool.Countries)
        {
            var owners = scenario.Countries.SelectMany((n, i) => n.Owns.Select(id => (id, i)))
                .ToDictionary(x => x.id, x => Palette[x.i % Palette.Length]);
            colors = [.. project.States.Select(s => owners.GetValueOrDefault(s.Id, Color.Gray))];
        }
        var profile = scenario.Environment;
        Color[] tints = [];
        if (profile?.GridColumns is { } columns)
        {
            var cells = profile.Cells;
            var step = 360d / columns;
            var west = cells[0].LongitudeE6 / 1e6 - step / 2;
            var row = 0;
            for (var y = 0; y < Height; y++)
            {
                var lat = 90 - (y + 0.5) * 180 / Height;
                while (row + columns < cells.Length && lat <
                    (cells[row].LatitudeE6 + cells[row + columns].LatitudeE6) / 2e6) row += columns;
                for (var x = 0; x < Width; x++)
                    _cells[y * Width + x] = row + (int)Math.Floor(((x + 0.5) * 360 / Width - west + 360) / step) % columns;
            }
            var effect = profile.Layers.ElementAtOrDefault(layer);
            var deposits = effect is DecayingField f
                ? f.Initial.Select(d => d.CellId).ToHashSet() : [];
            var mask = effect?.CellIds?.ToHashSet();
            tints = [.. cells.Select(c => tool switch
            {
                PaintTool.Climate => GlobeSurface.ClimateTint(c.Region),
                PaintTool.Weather => c.Monsoon ? new Color(73, 197, 188) : c.RidgeBlockPercent > 0 ?
                    new Color(195, 141, 104) : c.Upwind > c.CellId ? new Color(123, 116, 202) : new Color(82, 139, 186),
                PaintTool.Stations => profile.Stations.Contains(c.CellId) ? Color.Gold : Water,
                PaintTool.Effects => deposits.Contains(c.CellId) ? new Color(201, 125, 228) :
                    mask?.Contains(c.CellId) == true ? new Color(98, 190, 193) : Water,
                PaintTool.Preview when preview != null => Color.Lerp(new(72, 142, 212), new(234, 115, 70),
                    Math.Clamp((preview.Weather(c.CellId).TemperatureC10 + 200) / 550f, 0, 1)),
                _ => Water,
            })];
        }
        for (var i = 0; i < _pixels.Length; i++)
        {
            var state = _states[i];
            var color = state < 0 ? Water : colors[state];
            if (tool >= PaintTool.Climate && _cells[i] >= 0)
            {
                color = Color.Lerp(color, tints[_cells[i]], state < 0 ? 0.6f : 0.86f);
                if ((i >= Width && _cells[i] != _cells[i - Width]) || (i > 0 && _cells[i] != _cells[i - 1]))
                    color = Color.Lerp(color, Color.Black, 0.23f);
            }
            if (i >= Width && (_states[i - Width] != state || _states[i - 1] != state))
                color = state == selected || _states[i - Width] == selected || _states[i - 1] == selected
                    ? Color.Gold : new(208, 227, 221);
            _pixels[DisplayIndex(i, flat)] = color;
        }
    }

    private static int DisplayIndex(int i, bool flat) => !flat ? i :
        i % Width < Width / 2 ? i + Width / 2 : i - Width / 2;

    public void Highlight(Geometry stroke, bool flat) => Rasterize(stroke, (start, count) =>
    {
        for (var i = start; i < start + count; i++) _pixels[DisplayIndex(i, flat)] = Color.Gold;
    });

    public void Outline(IReadOnlyList<Coordinate> points, bool flat)
    {
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            var dx = Math.IEEERemainder(b.X - a.X, 360);
            var dy = b.Y - a.Y;
            var steps = 1 + (int)(Math.Max(Math.Abs(dx), Math.Abs(dy)) * Width / 360);
            for (var j = 0; j < steps; j++)
                _pixels[DisplayIndex(Pixel(a.X + dx * j / steps, a.Y + dy * j / steps), flat)] = Color.Gold;
            Highlight(ClimateGrid.Brush(a.X, a.Y, 0.7), flat);
        }
    }

    public void Upload(CommandList commands) => Texture.SetData(commands, _pixels);

    private void Rasterize(Geometry geometry, Action<int, int> span)
    {
        for (var p = 0; p < geometry.NumGeometries; p++)
        {
            if (geometry.GetGeometryN(p) is not Polygon polygon) continue;
            Ring(polygon.ExteriorRing.CoordinateSequence);
            for (var r = 0; r < polygon.NumInteriorRings; r++) Ring(polygon.GetInteriorRingN(r).CoordinateSequence);
            foreach (var y in _touched)
            {
                var xs = _rows[y];
                xs.Sort();
                for (var j = 1; j < xs.Count; j += 2)
                {
                    var start = (int)Math.Ceiling(xs[j - 1] - 0.5);
                    var count = (int)Math.Ceiling(xs[j] - 0.5) - start;
                    var x = (start + Width) % Width;
                    span(y * Width + x, Math.Min(count, Width - x));
                    if (x + count > Width) span(y * Width, x + count - Width);
                }
                xs.Clear();
            }
            _touched.Clear();
        }

        void Ring(CoordinateSequence ring)
        {
            for (var i = 1; i < ring.Count; i++)
            {
                var a = (90 - ring.GetY(i - 1)) * Height / 180;
                var b = (90 - ring.GetY(i)) * Height / 180;
                var start = Math.Max(0, (int)Math.Ceiling(Math.Min(a, b) - 0.5));
                var end = Math.Min(Height, (int)Math.Ceiling(Math.Max(a, b) - 0.5));
                for (var y = start; y < end; y++)
                {
                    if (_rows[y].Count == 0) _touched.Add(y);
                    var t = (y + 0.5 - a) / (b - a);
                    _rows[y].Add((ring.GetX(i - 1) * (1 - t) + ring.GetX(i) * t) * Width / 360);
                }
            }
        }
    }
}
