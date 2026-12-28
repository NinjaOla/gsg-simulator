using NetTopologySuite.Geometries;
using SimEngine.WorldEditor;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed partial class WorldEditorScene
{
    private readonly Canvas _handles = new();
    private Coordinate? _pin;
    private VertexIndex? _index;
    private VertexSelection? _selection;
    private Coordinate? _drag;
    private Vector2 _press;
    private Sprite? _mapSprite;
    private float _mapZoom = 1;
    private Vector2 _mapCenter;

    private void SetMapRegion()
    {
        _mapCenter = Vector2.Clamp(_mapCenter, new Vector2(-180, -90) * (1 - 1 / _mapZoom),
            new Vector2(180, 90) * (1 - 1 / _mapZoom));
        var width = Atlas.Width / _mapZoom;
        var height = Atlas.Height / _mapZoom;
        _mapSprite!.Region = new RectangleF((Atlas.Width - width) / 2 + _mapCenter.X * Atlas.PixelsPerDegree,
            (Atlas.Height - height) / 2 - _mapCenter.Y * Atlas.PixelsPerDegree, width, height);
    }

    private void NavigateMap()
    {
        var input = _game.Input;
        if (Pick(input.MousePosition) is not { } hit) return;
        if (input.MouseWheelDelta != 0)
        {
            _mapZoom = Math.Clamp(_mapZoom * MathF.Pow(1.4f, input.MouseWheelDelta), 1, 128);
            if (Pick(input.MousePosition) is { } next) _mapCenter += new Vector2(hit.Lon - next.Lon, hit.Lat - next.Lat);
            if (LineWidth != _atlas.LineWidth) _dirty = true;
        }
        else if (input.IsMouseButtonDown(MouseButton.Right))
            _mapCenter += input.MouseDelta * new Vector2(-1280, 720) * (360 / 740f / _mapZoom);
        else return;
        SetMapRegion();
    }

    private Vector2? Screen(Coordinate point)
    {
        var lon = (float)Math.IEEERemainder(point.X, 360);
        var lat = (float)point.Y;
        if (_flat)
        {
            var x = (lon - _mapCenter.X) * 740 / 360 * _mapZoom;
            var y = (_mapCenter.Y - lat) * 370 / 180 * _mapZoom;
            return Math.Abs(x) <= 370 && Math.Abs(y) <= 185 ? new(0.5f + x / 1280, 0.5f + y / 720) : null;
        }
        var normal = GeoProjection.ToUnitSphere(lon, lat);
        if (Vector3.Dot(normal, _camera.Entity.Transform.Position) < 4.5f) return null;
        var projected = Vector3.TransformCoordinate(normal * 4.5f, _camera.ViewProjectionMatrix);
        return new(0.5f + projected.X / 2, 0.5f - projected.Y / 2);
    }

    private void UpdateMarkers((float Lon, float Lat)? hit)
    {
        var used = 0;
        if (_tool != PaintTool.Vertices)
        {
            if (_pin != null && Screen(_pin) is { } pin)
            {
                Marker(pin, Color.Black, 17);
                Marker(pin, Color.Cyan, 13);
                Marker(pin, Color.Black, 7);
                Marker(pin, Color.White, 3);
            }
            HideUnused();
            return;
        }
        var input = _game.Input;
        var bounds = _game.Window.ClientBounds;
        var size = new Vector2(bounds.Width, bounds.Height);
        var mouse = input.MousePosition;
        VertexSelection? hover = null;
        if (input.IsKeyPressed(Keys.Delete) && _selection is { } selected && _drag == null)
            Perform(() => Edit(_index!.Edit(_world, selected, null)));

        if (hit is { } location && _world.Display(new(LayerKind.States)).Visible)
        {
            _index ??= new(_world);
            var point = new Coordinate(location.Lon, location.Lat);
            double radius = 0.01;
            foreach (var offset in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
                if (Pick(mouse + offset * 14 / size) is { } edge)
                    radius = Math.Max(radius, Math.Max(Math.Abs(Math.IEEERemainder(edge.Lon - point.X, 360)), Math.Abs(edge.Lat - point.Y)));
            Coordinate? vertex = null, insert = null;
            var bestVertex = _drag == null ? 9f : 5f;
            var bestEdge = _drag == null ? 7f : 4f;
            foreach (var segment in _index.Near(point, radius))
            {
                if (_drag != null && _selection!.Segments.Contains(segment)) continue;
                var a = segment.Start;
                if (Screen(a) is { } pos)
                {
                    var distance = ((pos - mouse) * size).Length();
                    if (distance < bestVertex) { bestVertex = distance; vertex = a; }
                    if (distance < 42 && used < 40) Marker(pos, Color.White, 5);
                }
                var closest = new LineSegment(a, segment.End).ClosestPoint(point);
                if (Screen(closest) is not { } projected) continue;
                var delta = ((projected - mouse) * size).Length();
                if (delta < bestEdge) { bestEdge = delta; insert = closest; }
            }
            var target = vertex ?? insert;
            if (_drag == null && target != null)
            {
                try
                {
                    hover = _index.Select(target);
                    _inspect.Text += $"\n{(hover.Coastal ? "Coast / lake" : "Inland border")}   States: {string.Join(", ", hover.States)}";
                }
                catch (InvalidDataException ex)
                {
                    _inspect.Text += $"\n{ex.Message}";
                }
            }
            if (input.IsMouseButtonPressed(MouseButton.Left) && !input.IsKeyDown(Keys.LeftShift))
            {
                _selection = null;
                if (hover != null) Perform(() =>
                {
                    _selection = hover;
                    WorldEdits.CheckGeography(_world, _selection.Coastal);
                    _press = mouse;
                    _drag = _selection.Point;
                });
            }
            if (_drag != null && ((mouse - _press) * size).Length() > 2)
                _drag = input.IsKeyDown(Keys.LeftAlt) ? point : target ?? point;
        }
        if (_drag != null && !input.IsMouseButtonDown(MouseButton.Left))
        {
            var destination = _drag;
            _drag = null;
            if (hit != null && (_selection!.Insert || !destination.Equals2D(_selection.Point)))
                Perform(() => Edit(_index!.Edit(_world, _selection, destination)));
        }
        if ((_drag == null ? hover ?? _selection : _selection) is { } current)
        {
            var center = _drag ?? current.Point;
            foreach (var end in current.Neighbors)
            {
                var dx = Math.IEEERemainder(end.X - center.X, 360);
                for (var j = 1; j <= 24; j++)
                    if (Screen(new(center.X + dx * j / 24, center.Y + (end.Y - center.Y) * j / 24)) is { } p)
                        Marker(p, Gold, 3);
            }
            if (Screen(center) is { } pos) Marker(pos, Color.OrangeRed, 9);
        }
        HideUnused();

        void HideUnused()
        {
            for (var i = used; i < _handles.Children.Count; i++) _handles.Children[i].Visibility = Visibility.Collapsed;
        }

        void Marker(Vector2 position, Color color, float width)
        {
            if (used == _handles.Children.Count)
            {
                var item = new Border();
                item.SetCanvasPinOrigin(new(0.5f, 0.5f, 0));
                _handles.Children.Add(item);
            }
            var marker = (Border)_handles.Children[used++];
            marker.Visibility = Visibility.Visible;
            marker.BackgroundColor = color;
            marker.Width = marker.Height = width;
            marker.SetCanvasRelativePosition(new(position.X, position.Y, 0));
        }
    }
}
