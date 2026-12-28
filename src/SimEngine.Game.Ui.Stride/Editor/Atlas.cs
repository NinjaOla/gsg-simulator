using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;
using Stride.Core.Mathematics;
using Stride.Graphics;

namespace SimEngine.Game.Ui.Stride;

internal enum PaintTool { World, Land, Ocean, States, Vertices, Countries, Climate, Weather, Effects, Planet, Reports, Preview }

/// <summary>Something to draw over the map. With <paramref name="Straight"/> it keeps to its longitudes, and otherwise takes the short way around the globe.</summary>
internal sealed record MapShape(IReadOnlyList<Coordinate> Points, bool Closed, bool Straight, bool Dots, Color Color);

internal sealed class Atlas : IDisposable
{
    internal const int PixelsPerDegree = 8;
    internal const int Width = 360 * PixelsPerDegree;
    internal const int Height = Width / 2;
    private readonly int[] _states = new int[Width * Height];
    private Geometry? _land;
    private bool[]? _mask;
    private readonly int[] _cells = new int[Width * Height];
    private readonly Color[] _pixels = new Color[Width * Height];
    private readonly List<double>[] _rows = Enumerable.Range(0, Height).Select(_ => new List<double>()).ToArray();
    private readonly List<int> _touched = [];
    private ImmutableArray<StateShape> _lastStates;
    private const int Tile = 10 * PixelsPerDegree;
    private const int Across = Width / Tile;
    private const int TileCount = Across * (Height / Tile);
    private readonly HashSet<int> _damage = [], _upload = [], _temporary = [];
    private readonly Color[] _tilePixels = new Color[Tile * Tile];
    private EnvironmentProfile? _layout;
    private Color[] _colors = [], _tints = [], _oceanTints = [];
    private (PaintTool Tool, int State, bool Flat, float Land, float Borders, float Overlay) _view;
    public int RedrawnTiles { get; private set; }
    /// <summary>Pixels on each side of a line. The whole map on screen shows only one in four, so a thin line would disappear.</summary>
    public int LineWidth { get; set; } = 1;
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

    public void Invalidate() => _lastStates = default;

    private static int TileAt(int i) => i / Width / Tile * Across + i % Width / Tile;

    private static IEnumerable<int> Tiles(Envelope box)
    {
        var left = (int)Math.Floor((box.MinX * PixelsPerDegree - 1) / Tile);
        var right = (int)Math.Floor((box.MaxX * PixelsPerDegree + 1) / Tile);
        var top = Math.Max(0, (int)((90 - box.MaxY) * PixelsPerDegree - 1) / Tile);
        var bottom = Math.Min(Height / Tile - 1, (int)((90 - box.MinY) * PixelsPerDegree + 1) / Tile);
        for (var y = top; y <= bottom; y++)
        for (var x = left; x <= right; x++)
            yield return y * Across + (x + Across) % Across;
    }

    private void Geography(ImmutableArray<StateShape> states, EditChanges? edit)
    {
        if (_lastStates == states) return;
        var full = _lastStates.IsDefault || states.Length < _lastStates.Length ||
            !_lastStates.Select(s => s.Id).SequenceEqual(states.Take(_lastStates.Length).Select(s => s.Id));
        if (full) _damage.UnionWith(Enumerable.Range(0, TileCount));
        else
            foreach (var change in EditChanges.Shapes(_lastStates, states, edit))
                foreach (var box in change.Footprints) _damage.UnionWith(Tiles(box));
        _lastStates = states;
        if (_damage.Count == 0) return;
        foreach (var tile in _damage)
            for (var y = 0; y < Tile; y++)
                Array.Fill(_states, -1, (tile / Across * Tile + y) * Width + tile % Across * Tile, Tile);
        for (var i = 0; i < states.Length; i++)
        {
            if (states[i].Shape is not { } shape) continue;
            for (var p = 0; p < shape.NumGeometries; p++)
            {
                var part = shape.GetGeometryN(p);
                if (!full && !Tiles(part.EnvelopeInternal).Any(_damage.Contains)) continue;
                Rasterize(part, (start, count) =>
                {
                    var end = start + count;
                    while (start < end)
                    {
                        var length = Math.Min(Tile - start % Tile, end - start);
                        if (full || _damage.Contains(TileAt(start))) Array.Fill(_states, i, start, length);
                        start += length;
                    }
                });
            }
        }
    }

    public static int Pixel(double lon, double lat) =>
        Math.Clamp((int)((90 - lat) * Height / 180), 0, Height - 1) * Width +
        (int)((lon + 360) * Width / 360) % Width;

    public int StateAt(double lon, double lat) => _states[Pixel(lon, lat)];
    public int CellAt(double lon, double lat) => _cells[Pixel(lon, lat)];
    public bool IsLand(double lon, double lat) => _mask?[Pixel(lon, lat)] == true;

    public void Redraw(WorldProject project, Scenario scenario, PaintTool tool, int selected,
        int layer, EnvironmentModel? preview, bool flat, EditChanges? edit, bool precipitationView, IEnumerable<MapShape> shapes)
    {
        var initial = _lastStates.IsDefault;
        Geography(project.States, edit);
        if (!ReferenceEquals(_land, project.PhysicalLand))
        {
            _land = project.PhysicalLand;
            _mask = _land == null ? null : new bool[Width * Height];
            if (_land != null) Rasterize(_land, (start, count) => Array.Fill(_mask!, true, start, count));
            _damage.UnionWith(Enumerable.Range(0, TileCount));
        }
        _damage.UnionWith(_temporary);
        _temporary.Clear();
        float Opacity(EditLayer key)
        {
            var value = project.Display(key);
            return value.Visible ? value.Opacity / 100f : 0;
        }
        var land = Opacity(new(LayerKind.Land));
        var borders = Opacity(new(LayerKind.States));
        var landColor = new Color(108, 145, 113);
        var colors = project.States.Select(s => Color.Lerp(Water,
            Color.Lerp(landColor, Palette[(s.Id - 1) % Palette.Length], borders), land)).ToArray();
        if (tool == PaintTool.Countries)
        {
            var owners = scenario.Countries.SelectMany((n, i) => n.Owns.Select(id => (id, i)))
                .ToDictionary(x => x.id, x => Palette[x.i % Palette.Length]);
            var amount = Opacity(new(LayerKind.Ownership, scenario.Id));
            for (var i = 0; i < colors.Length; i++)
                colors[i] = Color.Lerp(colors[i], owners.GetValueOrDefault(project.States[i].Id, Color.Gray), amount);
        }
        var profile = scenario.Environment;
        var overlay = tool switch
        {
            PaintTool.Climate => Opacity(new(LayerKind.Climate, scenario.Id)),
            PaintTool.Weather => Opacity(new(LayerKind.Weather, scenario.Id)),
            PaintTool.Reports => Opacity(new(LayerKind.Stations, scenario.Id)),
            PaintTool.Effects => Opacity(new(LayerKind.Effect, scenario.Id, profile?.Layers.ElementAtOrDefault(layer)?.Id)),
            PaintTool.Planet => Opacity(new(LayerKind.Climate, scenario.Id)),
            PaintTool.Preview when preview != null => 1f,
            _ => 0f,
        };
        var view = (tool, selected, flat, land, borders, overlay);
        var layoutChanged = initial || (_layout == null || profile == null
            ? _layout != profile : !EditChanges.SameLayout(_layout, profile));
        if (layoutChanged || _view != view) _damage.UnionWith(Enumerable.Range(0, TileCount));
        _view = view;
        _layout = profile;
        if (layoutChanged) Array.Fill(_cells, -1);
        Color[] tints = [];
        Color[] oceanTints = [];
        if (layoutChanged && profile?.GridColumns is { } columns)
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
        }
        if (overlay > 0 && profile?.GridColumns != null)
        {
            if (tool == PaintTool.Climate)
            {
                var normals = profile.Normals.ToDictionary(n => n.Id, n => n.Months);
                oceanTints = [.. profile.Cells.Select(c => GlobeSurface.ClimateTint(c.ClimateAt(false, normals[c.Normal!].AsSpan()), profile.ClimateZones))];
            }
            var effect = profile.Layers.ElementAtOrDefault(layer);
            var stations = profile.Stations.ToHashSet();
            var deposits = effect is DecayingField f
                ? f.Initial.Select(d => d.CellId).ToHashSet() : [];
            var mask = effect?.CellIds?.ToHashSet();
            var painted = tool == PaintTool.Planet ? project.Planet!.Cells.ToDictionary(c => c.CellId) : [];
            tints = [.. profile.Cells.Select(c => tool switch
            {
                PaintTool.Planet => PlanetTint(project.Planet!, c, painted.GetValueOrDefault(c.CellId), profile.GridColumns.Value),
                PaintTool.Climate => GlobeSurface.ClimateTint(c.Region, profile.ClimateZones),
                PaintTool.Weather => c.Monsoon ? new Color(73, 197, 188) : c.RidgeBlockPercent > 0 ?
                    new Color(195, 141, 104) : c.Upwind > c.CellId ? new Color(123, 116, 202) : new Color(82, 139, 186),
                PaintTool.Reports => stations.Contains(c.CellId) ? Color.Gold : Water,
                PaintTool.Effects => deposits.Contains(c.CellId) ? new Color(201, 125, 228) :
                    mask?.Contains(c.CellId) == true || effect is { RegionalOnly: true } && mask == null ? new Color(98, 190, 193) : Water,
                PaintTool.Preview when precipitationView && preview != null => Rain(preview.Weather(c.CellId)),
                PaintTool.Preview when preview != null => Color.Lerp(new(72, 142, 212), new(234, 115, 70),
                    Math.Clamp((preview.Weather(c.CellId).TemperatureC10 + 200) / 550f, 0, 1)),
                _ => Water,
            })];
        }
        if (_damage.Count < TileCount && (!_colors.AsSpan().SequenceEqual(colors) || !_tints.AsSpan().SequenceEqual(tints) ||
            !_oceanTints.AsSpan().SequenceEqual(oceanTints)))
        {
            for (var i = 0; i < _pixels.Length; i++)
            {
                var s = _states[i];
                var c = _cells[i];
                if (s >= 0 && (s >= _colors.Length || colors[s] != _colors[s]) ||
                    c >= 0 && overlay > 0 && (c >= _tints.Length || tints[c] != _tints[c] ||
                        oceanTints.Length > 0 && (c >= _oceanTints.Length || oceanTints[c] != _oceanTints[c])))
                    _damage.Add(TileAt(i));
            }
        }
        _colors = colors;
        _tints = tints;
        _oceanTints = oceanTints;
        RedrawnTiles = _damage.Count;
        foreach (var tile in _damage)
        for (var y = 0; y < Tile; y++)
        for (var x = 0; x < Tile; x++)
        {
            var i = (tile / Across * Tile + y) * Width + tile % Across * Tile + x;
            var left = i % Width == 0 ? i + Width - 1 : i - 1;
            var above = i < Width ? i : i - Width;
            var state = _states[i];
            var color = state < 0 ? Water : colors[state];
            if (state < 0 && _mask?[i] == true) color = Color.Lerp(Water, landColor, land);
            if (overlay > 0 && _cells[i] >= 0)
            {
                var tint = state < 0 && oceanTints.Length > 0 ? oceanTints[_cells[i]] : tints[_cells[i]];
                color = Color.Lerp(color, tint, overlay * (state < 0 ? 0.6f : 0.86f));
                if (_cells[i] != _cells[above] || _cells[i] != _cells[left])
                    color = Color.Lerp(color, Color.Black, 0.23f * overlay);
            }
            if (flat && (_states[above] != state || _states[left] != state))
                color = Color.Lerp(color, state == selected || _states[above] == selected || _states[left] == selected
                    ? Color.Gold : new(154, 173, 183), borders);
            _pixels[DisplayIndex(i, flat)] = color;
        }
        _upload.UnionWith(_damage);
        _damage.Clear();
        if (precipitationView && tool == PaintTool.Preview && overlay > 0 && profile != null && preview != null)
        {
            foreach (var cell in profile.Cells)
                if (preview.Wind(cell.CellId) is { } wind)
                    WindOverlay.Draw(Width, Height, cell, (int)MathF.Round(wind.East * 10), (int)MathF.Round(wind.North * 10), pixel => Mark(pixel, flat));
        }
        foreach (var shape in shapes) Draw(shape, flat);
    }

    private static Color PlanetTint(PlanetSpec planet, ClimateCell cell, SurfaceOverride? painted, int columns)
    {
        if (cell.Surface == ThermalSurface.Ocean) return new(25, 77, 133);
        var ground = painted?.Ground;
        var low = ground == null ? new Color(78, 170, 105) : GlobeSurface.ClimateTint(ground, null);
        return Color.Lerp(low, new(230, 174, 110), Math.Min(1, PlanetFiles.HeightOf(planet, cell, painted, columns) / 2000f) * (ground == null ? 1 : 0.5f));
    }

    private static Color Rain(WeatherDay day) => Color.Lerp(new(36, 44, 70), new(48, 208, 248),
        Math.Min(1, (day.RainMm10 + day.SnowfallMm10) / 200f));

    private static int DisplayIndex(int i, bool flat) => !flat ? i :
        i % Width < Width / 2 ? i + Width / 2 : i - Width / 2;

    public void Highlight(Geometry stroke, bool flat) => Rasterize(stroke, (start, count) =>
    {
        for (var i = start; i < start + count; i++) Mark(i, flat);
    });

    private void Mark(int i, bool flat, Color? color = null)
    {
        _pixels[DisplayIndex(i, flat)] = color ?? Color.Gold;
        _temporary.Add(TileAt(i));
        _upload.Add(TileAt(i));
    }

    public void Outline(IReadOnlyList<Coordinate> points, bool flat) => Draw(new(points, true, false, true, Color.Gold), flat);

    public void Draw(MapShape shape, bool flat)
    {
        for (var i = 0; i < shape.Points.Count; i++)
        {
            var a = shape.Points[i];
            if (shape.Dots) Rasterize(ClimateGrid.Brush(Math.IEEERemainder(a.X, 360), a.Y, 0.7), (start, count) =>
            {
                for (var p = start; p < start + count; p++) Mark(p, flat, shape.Color);
            });
            if (shape.Closed || i + 1 < shape.Points.Count) Line(a, shape.Points[(i + 1) % shape.Points.Count], flat, shape);
        }
    }

    private void Line(Coordinate a, Coordinate b, bool flat, MapShape shape)
    {
        var dx = shape.Straight ? b.X - a.X : Math.IEEERemainder(b.X - a.X, 360);
        var dy = b.Y - a.Y;
        var steps = 1 + (int)(Math.Max(Math.Abs(dx), Math.Abs(dy)) * Width / 360);
        for (var j = 0; j < steps; j++)
        {
            var at = Pixel(a.X + dx * j / steps, a.Y + dy * j / steps);
            for (var y = Math.Max(0, at / Width - LineWidth); y <= Math.Min(Height - 1, at / Width + LineWidth); y++)
            for (var x = -LineWidth; x <= LineWidth; x++)
                Mark(y * Width + (at % Width + x + Width) % Width, flat, shape.Color);
        }
    }

    public void Upload(CommandList commands)
    {
        if (_upload.Count > 32) Texture.SetData(commands, _pixels);
        else foreach (var tile in _upload)
        {
            var x = (tile % Across * Tile + (_view.Flat ? Width / 2 : 0)) % Width;
            var y = tile / Across * Tile;
            for (var row = 0; row < Tile; row++)
                Array.Copy(_pixels, (y + row) * Width + x, _tilePixels, row * Tile, Tile);
            Texture.SetData(commands, _tilePixels, 0, 0, new ResourceRegion(x, y, 0, x + Tile, y + Tile, 1));
        }
        _upload.Clear();
    }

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
