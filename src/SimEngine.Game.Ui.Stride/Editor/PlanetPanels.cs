using System.Collections.Immutable;
using System.Globalization;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;
using Stride.Core.Mathematics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

/// <summary>The tool Planet: everything the simulated weather runs on.</summary>
internal sealed partial class WorldEditorScene
{
    private const int HeightPart = 2, GroundPart = 3, MountainPart = 4, FirstFeature = 5;
    private static readonly string[] Parts = ["Planet settings", "Orbit, sea and quakes", "Heights", "Ground", "Mountains", .. FeatureType.All.Select(t => t.Title)];
    private static readonly Color Chosen = new(90, 235, 240), Faint = new(150, 150, 150);

    private int _part, _item;
    /// <summary>The clicked point that Delete removes, and whether the mouse is moving it.</summary>
    private int _point = -1;
    private bool _movePoint;
    /// <summary>The name of the item whose shape is being changed. Null = the next one is new.</summary>
    private string? _redrawn;
    private bool _simulate = true;

    private FeatureType? Drawn => _tool == PaintTool.Planet && _part >= FirstFeature ? FeatureType.All[_part - FirstFeature] : null;
    private bool Drawing => DrawsAreas || _tool == PaintTool.Planet && _part >= MountainPart;
    private bool PaintsCells => _tool == PaintTool.Planet && _part is HeightPart or GroundPart;
    private bool PreviewIsSimulated => _world.Planetary || _world.Simulated && _simulate;

    private int LineWidth => !_flat ? 1 : _mapZoom < 2 ? 2 : _mapZoom < 4 ? 1 : 0;

    private FeatureShape DrawnShape => DrawsAreas ? FeatureShape.Area : Drawn?.Shape ?? FeatureShape.Line;

    private IEnumerable<PaintTool> Tools() => Enum.GetValues<PaintTool>().Where(t => t switch
    {
        PaintTool.Climate or PaintTool.Weather or PaintTool.Effects => !_world.Planetary,
        PaintTool.Planet => _world.Simulated,
        _ => true,
    });

    private string GroundName() => _world.Planet!.Grounds.ElementAtOrDefault(_ground)?.Name ?? throw new InvalidDataException("Add a kind of ground first.");

    private void PlanetPanel(StackPanel p, Action markReports)
    {
        Dropdown(p, "Part of the planet", Parts.Length, _part, i => Parts[i], i =>
        {
            _part = i;
            _item = 0;
            _polygon = _resetGround = false;
            CancelGesture();
            _refresh = true;
        });
        switch (_part)
        {
            case 0: SettingsPanel(p, markReports); break;
            case 1: OrbitPanel(p); break;
            case HeightPart: HeightsPanel(p); break;
            case GroundPart: GroundPanel(p); break;
            case MountainPart: MountainsPanel(p); break;
            default: FeaturePanel(p, Drawn!); break;
        }
    }

    private void SettingsPanel(StackPanel p, Action markReports)
    {
        var planet = _world.Planet!;
        var w = planet.Weather;
        var (year, day) = Fields(p, "Year (30-5000 days)", planet.YearDays, "Day (12-240 hours)", w.DayHours);
        var (gravity, tilt) = Fields(p, "Gravity (6-14 m/s2)", w.Gravity, "Tilt (0-45 degrees)", w.AxialTilt);
        var (sun, co2) = Fields(p, "Sun (1225-1500 W/m2)", w.SunlightWm2, "CO2 (100-5000 ppm)", w.Co2Ppm);
        var height = Field(p, planet.HeightMap == null ? "Usual height of land (m)" : "Height of new land (m)", Text(planet.LandHeightM));
        Button(p, "Apply planet", () => Edit(_world.SetPlanet(Number(year, 30, 5000), Number(height, 1, PlanetSpec.MaxHeightM), planet.Weather with
        {
            DayHours = Read(day), Gravity = Read(gravity), AxialTilt = Read(tilt), SunlightWm2 = Read(sun), Co2Ppm = Read(co2),
        })));
        Button(p, "Like Earth", () => Edit(_world.SetPlanet(365, planet.LandHeightM, SimulatedWeatherSettings.EarthLike with
        {
            AtlanticSinking = planet.Weather.AtlanticSinking, Hurricanes = planet.Weather.Hurricanes, Quakes = planet.Weather.Quakes,
        })));
        Button(p, "Mark report cells", markReports);
        Label(p, $"The year counts days of 24 hours, the day is from noon to noon. Radius {_world.RadiusKm} km: change it in World. " +
            "After a change, make starting weather again, or the old weather adapts during the game.");
    }

    private void OrbitPanel(StackPanel p)
    {
        var planet = _world.Planet!;
        var w = planet.Weather;
        var (oval, near) = Fields(p, "Oval orbit (0-0.1)", w.Eccentricity, "Closest on day (0-365)", w.PerihelionDay);
        var rate = Field(p, "Quakes (1 = as in nature)", Text(w.QuakeRate));
        Button(p, "Apply orbit and quakes", () => Set(w with { Eccentricity = Read(oval), PerihelionDay = Read(near), QuakeRate = Read(rate) }));
        Switch("Rotation", w.Rotation, on => w with { Rotation = on });
        Switch("Ocean currents", w.OceanCurrents, on => w with { OceanCurrents = on });
        Switch("Sinking sea", w.AtlanticSinking, on => w with { AtlanticSinking = on });
        Switch("Hurricanes", w.Hurricanes, on => w with { Hurricanes = on });
        Switch("Quakes and volcanoes", w.Quakes, on => w with { Quakes = on });
        Label(p, "The sinking sea, quakes and volcanoes also need to be drawn: choose them under Part of the planet.");

        void Switch(string label, bool on, Func<bool, SimulatedWeatherSettings> change) =>
            Button(p, $"{label}: {(on ? "on" : "off")}", () => Set(change(!on)), on);
        void Set(SimulatedWeatherSettings value) => Edit(_world.SetPlanet(planet.YearDays, planet.LandHeightM, value));
    }

    private void HeightsPanel(StackPanel p)
    {
        Label(p, "Green land, tan highlands. The climate follows from land, heights, sea and sun.");
        var elevation = Field(p, "Height (m)", _elevation.ToString(CultureInfo.InvariantCulture));
        Button(p, "Paint height", () => PaintWith(elevation, false), !_resetGround);
        Button(p, "Reset to usual land", () => PaintWith(elevation, true), _resetGround);
        Label(p, "Set the brush on the left, or draw a polygon. Mountain ranges are drawn as lines under Mountains.");

        void PaintWith(EditText height, bool reset)
        {
            _elevation = Number(height, 1, PlanetSpec.MaxHeightM);
            _resetGround = reset;
            _refresh = true;
        }
    }

    private void GroundPanel(StackPanel p)
    {
        var grounds = _world.Planet!.Grounds;
        _ground = Math.Max(0, Math.Min(_ground, grounds.Length - 1));
        var ground = grounds.IsEmpty ? Ground.Sand : grounds[_ground];
        if (grounds.IsEmpty) Label(p, "All land is ordinary soil. Add a kind of ground to paint something else.");
        else
        {
            Dropdown(p, "Ground", grounds.Length, _ground, i => grounds[i].Name, i => _ground = i);
            Pair(p, "Paint", () => PaintWith(false), "Reset", () => PaintWith(true));
            Label(p, _resetGround ? "Painting: back to usual land and height." : $"Painting: {ground.Name}.");
        }
        var (reflects, water) = Fields(p, "Reflects (0.02-0.9)", ground.Reflects, "Water (1-500 mm)", ground.SoilWaterMm);
        var (heat, plants) = Fields(p, "Heat (0.2-5, soil 1)", ground.HeatStorage, "Plants (1 = yes)", ground.Plants ? 1 : 0);
        Ground Values() => ground with { Reflects = Read(reflects), SoilWaterMm = Read(water), HeatStorage = Read(heat), Plants = YesNo(plants) > 0 };
        if (!grounds.IsEmpty)
            Pair(p, "Change", () => Edit(_world.ChangeGround(Values())), "Remove", () => Edit(_world.RemoveGround(ground.Name)));
        var name = Field(p, "New kind of ground", grounds.IsEmpty ? ground.Name : "");
        Button(p, "Add with these values", () =>
        {
            Edit(_world.AddGround(Values() with { Name = name.Text.Trim() }));
            _ground = _world.Planet!.Grounds.Length - 1;
        });

        void PaintWith(bool reset)
        {
            _resetGround = reset;
            _refresh = true;
        }
    }

    private void MountainsPanel(StackPanel p)
    {
        Label(p, "Click a line along the crest, then Apply. The land rises to it. Wind has to climb, so rain falls on one side.");
        var ranges = _world.Planet!.Mountains;
        if (ranges.IsEmpty) return;
        _item = Math.Min(_item, ranges.Length - 1);
        var range = ranges[_item];
        Choose(p, ranges.Length, i => ranges[i].Name);
        var name = Field(p, "Name", range.Name);
        var (crest, width) = Fields(p, "Crest (m)", range.CrestM, "Half width (km)", Math.Round(range.HalfWidthKm, 3));
        var foot = Field(p, "Counts as mountain above (m)", Text(range.FootM ?? MountainLine.UsualFootM));
        Button(p, "Apply values", () => Edit(_world.ChangeRange(range.Name, range with
        {
            Name = name.Text.Trim(), CrestM = Number(crest, 0, PlanetSpec.MaxHeightM),
            HalfWidthKm = Read(width) == Math.Round(range.HalfWidthKm, 3) ? range.HalfWidthKm : Read(width),
            FootM = Read(foot) == (range.FootM ?? MountainLine.UsualFootM) ? range.FootM : Read(foot),
        })));
        Pair(p, "Edit shape", () => StartShape(range.Name, range.Line), "Remove", () => Edit(_world.RemoveRange(range.Name)));
        Label(p, range.CrestM == 0 ? "Crest 0: the range only names land that is already high." : "Crest 0 leaves the land as it is.");
    }

    private void FeaturePanel(StackPanel p, FeatureType type)
    {
        Label(p, type.Hint);
        var planet = _world.Planet!;
        if (type.Kind == FeatureKind.IceSheet)
        {
            var from = Field(p, "Ice cap from latitude", "75");
            Pair(p, "North cap", () => Cap(1), "South cap", () => Cap(-1));

            void Cap(int side)
            {
                double edge = side * Math.Clamp(Math.Abs(Read(from)), 1, 89), pole = side * 90;
                Edit(_world.AddFeature(new(type.Kind, "", [new(-180, edge), new(180, edge), new(180, pole), new(-180, pole)])));
                _item = int.MaxValue;
            }
        }
        if (type.Kind == FeatureKind.SinkingSea)
        {
            var sea = planet.Sinking ?? SinkingStrength.Usual;
            var (strength, contrast) = Fields(p, "Most (million m3/s)", sea.Strength, "At contrast (C)", sea.Contrast);
            Button(p, "Apply strength", () => Edit(_world.SetSinking(Read(strength), Read(contrast))));
        }
        var items = planet.Of(type.Kind).ToArray();
        if (items.Length == 0) return;
        _item = Math.Min(_item, items.Length - 1);
        var item = items[_item];
        Choose(p, items.Length, i => items[i].Name);
        var name = Field(p, "Name", item.Name);
        if (type.GroupLabel is { } group)
        {
            var groups = type.GroupsOf(planet);
            Dropdown(p, group, groups.Length, groups.IndexOf(item.Group!), i => groups[i], i => Edit(_world.ChangeFeature(item.Name, item with { Group = groups[i] })));
        }
        (EditText South, EditText North, EditText West, EditText East)? box = null;
        if (type.Shape == FeatureShape.Box)
        {
            var (south, north) = Fields(p, "South", item.SouthWest.Latitude, "North", item.NorthEast.Latitude);
            var (west, east) = Fields(p, "West", item.SouthWest.Longitude, "East", item.NorthEast.Longitude);
            box = (south, north, west, east);
        }
        var inputs = new List<(FeatureField Field, EditText Input, string Before)>();
        for (var i = 0; i < type.Fields.Length; i += 2)
        {
            // Two in a row, or the longer kinds would not fit on the screen.
            var pair = type.Fields.Skip(i).Take(2).ToArray();
            if (pair.Length == 1) Add(pair[0], Field(p, Labels(pair[0]), Shown(pair[0])));
            else
            {
                var row = Row(p);
                foreach (var field in pair) Add(field, Field(row[inputs.Count % 2], Labels(field), Shown(field)));
            }
        }
        Button(p, "Apply values", () => Edit(_world.ChangeFeature(item.Name, Changed())));
        Pair(p, box == null ? "Edit shape" : "Draw again", () => StartShape(item.Name, box == null ? item.Points : []), "Remove", () => Edit(_world.RemoveFeature(type.Kind, item.Name)));
        Label(p, $"{items.Length} on this planet. Shift-click the map to choose the nearest.");

        void Add(FeatureField field, EditText input) => inputs.Add((field, input, input.Text));
        string Labels(FeatureField field) => field.YesNo ? $"{field.Label} (1 = yes)" : type.PerPoint ? $"{field.Label}: one, or for each point" : field.Label;
        string Shown(FeatureField field) => !type.PerPoint || item.Along.IsDefaultOrEmpty ? Text(item.Value(field.Name)) :
            item.Along.Distinct().Count() == 1 ? Text(item.Along[0]) : item.Along.Length <= 12 ? string.Join(' ', item.Along.Select(Text)) : "different";

        PlanetFeature Changed()
        {
            var next = item with { Name = name.Text.Trim() };
            if (box is { } b) next = next with { Points = [new(Read(b.West), Read(b.South)), new(Read(b.East), Read(b.North))] };
            foreach (var (field, input, before) in inputs)
            {
                if (input.Text == before) continue;
                var numbers = input.Text.Split((char[])[' ', ';'], StringSplitOptions.RemoveEmptyEntries);
                if (type.PerPoint && numbers.Length > 1)
                    next = next with { Along = [.. numbers.Select(n => double.Parse(n, NumberStyles.Float, CultureInfo.InvariantCulture))] };
                else next = next with { Values = next.Values.SetItem(field.Name, field.YesNo ? YesNo(input) : Read(input)), Along = default };
            }
            return next;
        }
    }

    private void Choose(StackPanel p, int count, Func<int, string> name) => Dropdown(p, "Selected", count, _item, name, i =>
    {
        _item = i;
        CancelGesture();
    });

    private void StartShape(string name, IEnumerable<MapPoint> points)
    {
        CancelGesture();
        _vertices.AddRange(points.Select(p => new Coordinate(p.Longitude, p.Latitude)));
        _redrawn = name;
        _dirty = true;
        _message.Text = _vertices.Count == 0 ? $"Click the new corners of {name}, then Apply. Esc cancels."
            : $"Changing {name}: drag a point, click a line to add one, Delete removes the last one clicked. Then Apply. Esc cancels.";
    }

    /// <summary>Apply on the left: adds what was clicked, or gives the chosen item its new shape.</summary>
    private void FinishShape()
    {
        if (DrawsAreas)
        {
            FinishArea();
            return;
        }
        var planet = _world.Planet!;
        if (Drawn is not { } type)
        {
            if (_redrawn is { } old && planet.Mountains.First(m => m.Name == old) is var range)
                Edit(_world.ChangeRange(old, range with { Line = [.. _vertices.Select(v => new MapPoint(v.X, v.Y))] }));
            else
            {
                Edit(_world.DrawRange(_vertices, 3000, 250));
                _item = int.MaxValue;
            }
        }
        else if (_redrawn is { } name)
        {
            var item = planet.Of(type.Kind).First(f => f.Name == name);
            // Ice around a pole follows the edge of the map, which counts as crossing the date line.
            var points = item.Type.Shape == FeatureShape.Area && item.SpansMap ? [.. _vertices.Select(v => new MapPoint(v.X, v.Y))] : type.Draw(_vertices);
            Edit(_world.ChangeFeature(name, item.WithPoints(points)));
        }
        else
        {
            var points = type.Draw(_vertices);
            var groups = type.GroupsOf(planet);
            var group = type.Kind switch
            {
                FeatureKind.Volcano => planet.Of(FeatureKind.QuakeZone).FirstOrDefault(z => Inside(z, points[0]))?.Name ?? groups.FirstOrDefault(),
                // Each part of the sinking sea is needed once, so they come in turn.
                FeatureKind.SinkingSea => groups.FirstOrDefault(g => !planet.Of(type.Kind).Any(f => f.Group == g)) ?? groups[0],
                _ => groups.IsEmpty ? null : groups[0],
            };
            Edit(_world.AddFeature(new(type.Kind, "", points) { Group = group }));
            _item = int.MaxValue;
        }
        _message.Text = "Applied. Its name and values are on the right.";

        static bool Inside(PlanetFeature zone, MapPoint at) => at.Latitude >= zone.SouthWest.Latitude && at.Latitude <= zone.NorthEast.Latitude &&
            new[] { -360, 0, 360 }.Any(turn => at.Longitude + turn >= zone.SouthWest.Longitude && at.Longitude + turn <= zone.NorthEast.Longitude);
    }

    private void ClickShape(Coordinate at, bool choose)
    {
        if (choose)
        {
            ChooseNearest(at);
            return;
        }
        if (DrawsAreas) DrawCheck();
        else WorldEdits.Require(_world, new(LayerKind.Weather, Current.Id), "draw");
        var (most, shape) = (Drawn?.Most ?? 500, DrawnShape);
        var best = 9f;
        _point = -1;
        for (var i = 0; i < _vertices.Count; i++)
            if (Pixels(_vertices[i]) is { } away && away < best) (best, _point) = (away, i);
        if (_point < 0 && most > 2 && shape is FeatureShape.Area or FeatureShape.Line)
        {
            best = 7;
            var closing = shape == FeatureShape.Area && _vertices.Count > 2 ? 0 : 1;
            for (var i = 0; i + closing < _vertices.Count; i++)
            {
                var (a, b) = (_vertices[i], _vertices[(i + 1) % _vertices.Count]);
                var near = new LineSegment(a, new(a.X + Across(shape, a, b), b.Y)).ClosestPoint(at);
                if (Pixels(near) is { } away && away < best) (best, _point) = (away, i + 1);
            }
            if (_point >= 0) _vertices.Insert(_point, at);
        }
        if (_point < 0)
        {
            if (_vertices.Count >= most && most <= 2) _vertices.Clear();
            else if (_vertices.Count >= most) throw new InvalidDataException($"Use at most {most} points.");
            _vertices.Add(at);
            _point = _vertices.Count - 1;
        }
        _movePoint = true;
        _dirty = true;
        if (_redrawn == null) _message.Text = _vertices.Count >= (DrawsAreas ? 3 : Drawn?.Least ?? 2) ? "Apply to keep it. Drag a point to move it, Esc cancels." : "Click the next point.";
    }

    /// <summary>How far a place is from the mouse on the screen, or null if it is out of sight.</summary>
    private float? Pixels(Coordinate place)
    {
        var bounds = _game.Window.ClientBounds;
        return Screen(place) is { } at ? ((at - _game.Input.MousePosition) * new Vector2(bounds.Width, bounds.Height)).Length() : null;
    }

    /// <summary>Outlines keep to the map. Lines take the short way around the globe.</summary>
    private static double Across(FeatureShape shape, Coordinate a, Coordinate b) => shape == FeatureShape.Area ? b.X - a.X : Math.IEEERemainder(b.X - a.X, 360);

    private void MovePoint((float Lon, float Lat)? hit)
    {
        var input = _game.Input;
        if (!Drawing || _point < 0 || _point >= _vertices.Count) return;
        if (_movePoint && input.IsMouseButtonDown(MouseButton.Left))
        {
            // Only after a real movement: a click on a point must not shift it.
            if (hit is { } at && Pixels(_vertices[_point]) is > 3)
            {
                _vertices[_point] = new(at.Lon, at.Lat);
                _dirty = true;
            }
            return;
        }
        _movePoint = false;
        if (!input.IsKeyPressed(Keys.Delete) || _fields.Any(f => f.IsSelectionActive)) return;
        _vertices.RemoveAt(_point);
        _point = -1;
        _dirty = true;
    }

    private void ChooseNearest(Coordinate at)
    {
        var shapes = DrawsAreas ? AreaShapes().Select(a => a.Shape) : Drawn is { } type
            ? _world.Planet!.Of(type.Kind).Select(f => Outline(f, Color.Gold)) : _world.Planet!.Mountains.Select(m => Line(m, Color.Gold));
        var (best, chosen) = (double.MaxValue, -1);
        foreach (var (shape, i) in shapes.Select((s, i) => (s, i)))
            for (var k = 0; k < shape.Points.Count; k++)
            {
                var a = shape.Points[k];
                var b = shape.Closed ? shape.Points[(k + 1) % shape.Points.Count] : shape.Points[Math.Min(k + 1, shape.Points.Count - 1)];
                // Degrees of longitude shrink towards the poles.
                var scale = Math.Cos(at.Y * Math.PI / 180);
                var x = Math.IEEERemainder(a.X - at.X, 360) * scale;
                var distance = new LineSegment(x, a.Y, x + (shape.Straight ? b.X - a.X : Math.IEEERemainder(b.X - a.X, 360)) * scale, b.Y).Distance(new Coordinate(0, at.Y));
                if (distance < best) (best, chosen) = (distance, i);
            }
        if (chosen < 0) return;
        CancelGesture();
        if (DrawsAreas) ChooseArea(chosen);
        else _item = chosen;
        _refresh = true;
    }

    private static MapShape Line(MountainLine range, Color color) => new([.. range.Line.Select(p => new Coordinate(p.Longitude, p.Latitude))], false, false, false, color);

    private static MapShape Outline(PlanetFeature feature, Color color)
    {
        Coordinate[] points = [.. feature.Points.Select(p => new Coordinate(p.Longitude, p.Latitude))];
        return feature.Type.Shape == FeatureShape.Box ? new(Corners(points[0], points[1]), true, true, false, color) :
            new(points, feature.Type.Shape == FeatureShape.Area, feature.Type.Shape == FeatureShape.Area, false, color);
    }

    private static Coordinate[] Corners(Coordinate a, Coordinate b) => [a, new(b.X, a.Y), b, new(a.X, b.Y)];

    /// <summary>What the chosen part of the planet draws over the map. The selected item comes last, on top.</summary>
    private List<MapShape> PlanetShapes()
    {
        if (ZonesOpen || LayersOpen) return [.. AreaShapes().Select(a => a.Shape).Where(s => _redrawn == null || s.Color != Chosen).OrderBy(s => s.Color == Faint ? 0 : s.Color == Chosen ? 2 : 1)];
        if (_tool != PaintTool.Planet || _world.Planet is not { } planet) return [];
        var shapes = new List<MapShape>();
        var kind = Drawn?.Kind;
        if (_part is HeightPart or GroundPart || kind == FeatureKind.Ridge) shapes.AddRange(planet.Mountains.Select(m => Line(m, Faint)));
        if (kind is FeatureKind.Plate or FeatureKind.Volcano) shapes.AddRange(planet.Of(FeatureKind.QuakeZone).Select(z => Outline(z, Faint)));
        if (_part == MountainPart)
            shapes.AddRange(Ordered(planet.Mountains.Select((m, i) => (m.Name, Line(m, i == Selected(planet.Mountains.Length) ? Chosen : Color.Gold)))));
        else if (kind != null)
        {
            var items = planet.Of(kind.Value).ToArray();
            shapes.AddRange(Ordered(items.Select((f, i) => (f.Name, Outline(f, i == Selected(items.Length) ? Chosen : Color.Gold)))).SelectMany(s => Drawn!.Shape == FeatureShape.Points ? Dots(s) : [s]));
        }
        return shapes;

        int Selected(int count) => Math.Min(_item, count - 1);
        IEnumerable<MapShape> Ordered(IEnumerable<(string Name, MapShape Shape)> all) => all.Where(s => s.Name != _redrawn).Select(s => s.Shape).OrderBy(s => s.Color == Chosen);
    }

    private static IEnumerable<MapShape> Dots(MapShape shape) => shape.Points.Select(p => new MapShape([p], false, false, true, shape.Color));

    /// <summary>What has been clicked so far.</summary>
    private void DrawVertices()
    {
        if (_vertices.Count == 0) return;
        var shape = DrawnShape;
        var clicked = new MapShape([.. _vertices], shape == FeatureShape.Area && _vertices.Count > 2, shape == FeatureShape.Area, true, Color.White);
        if (shape == FeatureShape.Points)
            foreach (var dot in Dots(clicked)) _atlas.Draw(dot, _flat);
        else if (shape == FeatureShape.Box && _vertices.Count == 2)
        {
            var width = Math.IEEERemainder(_vertices[1].X - _vertices[0].X, 360);
            _atlas.Draw(new(Corners(_vertices[0], new(_vertices[0].X + width, _vertices[1].Y)), true, true, false, Color.White), _flat);
            foreach (var dot in Dots(clicked)) _atlas.Draw(dot, _flat);
        }
        else _atlas.Draw(clicked, _flat);
    }

    private static double YesNo(EditText input) => input.Text.Trim().ToLowerInvariant() switch
    {
        "1" or "yes" => 1,
        "0" or "no" => 0,
        _ => throw new InvalidDataException($"{input.Name}: enter 1 for yes or 0 for no."),
    };

    private static double Read(EditText input) =>
        double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n : throw new InvalidDataException($"{input.Name}: enter a finite number.");

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    private const string HalfRow = "half row";

    private static StackPanel[] Row(StackPanel p)
    {
        StackPanel[] columns = [new() { Orientation = Orientation.Vertical }, new() { Orientation = Orientation.Vertical }];
        var row = new UniformGrid { Columns = 2, Rows = 1 };
        foreach (var column in columns)
        {
            column.Name = HalfRow;
            column.Margin = new Thickness(0, 0, 4, 0);
            row.Children.Add(column);
        }
        columns[1].SetGridColumn(1);
        p.Children.Add(row);
        return columns;
    }

    private (EditText First, EditText Second) Fields(StackPanel p, string first, double a, string second, double b)
    {
        var row = Row(p);
        return (Field(row[0], first, Text(a)), Field(row[1], second, Text(b)));
    }
}
