using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.State.Movement;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed class UnitOverlay(SessionStateCache state, string playerId, Canvas canvas, SpriteFont font, float radius,
    IReadOnlyDictionary<string, TransportLink> links)
{
    private readonly Dictionary<uint, Border> _markers = [];
    private readonly List<Border> _dots = [];
    private readonly List<TextBlock> _closures = [];
    public MapLayers Layers { get; set; }
    private MapLayers _inRange;

    public bool Shows(TransportLink link) => (Layers & _inRange).HasFlag(link.Kind switch
    {
        "airport" => MapLayers.Airports,
        "port" => MapLayers.Ports,
        "rail" => MapLayers.Railways,
        _ => MapLayers.Roads,
    });

    public TransportLink? NearestLink(float lon, float lat)
    {
        if ((Layers & _inRange) == 0) return null;
        var scale = MathF.Cos(MathUtil.DegreesToRadians(lat));
        Vector2 Offset(GroundPoint p) => new((float)(p.Longitude - lon) * scale, (float)(p.Latitude - lat));
        var best = 0.02f * 0.02f;
        TransportLink? nearest = null;
        foreach (var link in links.Values)
        {
            if (!Shows(link)) continue;
            var a = Offset(link.Points[0]);
            foreach (var p in link.Points)
            {
                var b = Offset(p);
                var ab = b - a;
                var t = ab.LengthSquared() == 0 ? 0 : Math.Clamp(-Vector2.Dot(a, ab) / ab.LengthSquared(), 0, 1);
                var distance = (a + t * ab).LengthSquared();
                if (distance < best)
                {
                    nearest = link;
                    best = distance;
                }
                a = b;
            }
        }
        return nearest;
    }
    public uint? Selected { get; private set; }
    public int DeployTypeIndex { get; set; }

    public bool Update(GlobeOrbitCameraController orbit, InputManager input, bool overPanel)
    {
        canvas.Visibility = !orbit.InOverview && orbit.Target.IsHome ? Visibility.Visible : Visibility.Collapsed;
        _inRange = MapLayers.None;
        if (canvas.Visibility != Visibility.Visible) return false;
        if (orbit.Zoom >= GlobeLines.TransportMinZoom)
            _inRange |= MapLayers.Roads | MapLayers.Railways;
        if (orbit.Zoom >= SettlementOverlay.HubMinZoom)
            _inRange |= MapLayers.Airports | MapLayers.Ports;
        var owner = state.GetControlledCountry(playerId)?.ControllableEntityId;
        var units = state.Units;
        if (units.Count < _markers.Count || units.Any(u => !_markers.ContainsKey(u.Id)))
        {
            var live = units.Select(u => u.Id).ToHashSet();
            foreach (var id in _markers.Keys.Where(id => !live.Contains(id)).ToArray())
            {
                canvas.Children.Remove(_markers[id]);
                _markers.Remove(id);
                if (Selected == id) Selected = null;
            }
        }
        if (input.IsKeyPressed(Keys.N))
        {
            var owned = units.Where(u => u.Owner == owner).Select(u => u.Id).ToArray();
            if (owned.Length > 0) Selected = owned[(Array.IndexOf(owned, Selected ?? 0) + 1) % owned.Length];
        }
        var eye = orbit.Camera.Entity.Transform.Position - orbit.Target.Center;
        var closures = 0;
        foreach (var id in state.ClosedLinks)
        {
            if (!links.TryGetValue(id, out var link) || !Shows(link)) continue;
            var middle = link.Points[link.Points.Length / 2];
            if (Project(middle.Longitude, middle.Latitude) is not { } pos || !Visible(pos)) continue;
            if (_closures.Count == closures)
            {
                var cross = new TextBlock { Font = font, TextSize = 22, TextColor = Color.Red, Text = "X" };
                cross.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
                canvas.Children.Add(cross);
                _closures.Add(cross);
            }
            _closures[closures].Visibility = Visibility.Visible;
            _closures[closures++].SetCanvasRelativePosition(new Vector3(pos, 0));
        }
        for (var i = closures; i < _closures.Count; i++) _closures[i].Visibility = Visibility.Collapsed;
        var nearest = 14f * 14f;
        uint? clicked = null;
        foreach (var unit in units)
        {
            if (!_markers.TryGetValue(unit.Id, out var marker))
            {
                if (unit.Owner == owner) Selected = unit.Id;
                marker = new Border
                {
                    Name = $"unit-{unit.Id}", Width = 28, Height = 19,
                    BorderThickness = new Thickness(2, 2, 2, 2),
                    Content = new TextBlock { Font = font, TextSize = 13, TextColor = Color.White,
                        Text = unit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), HorizontalAlignment = HorizontalAlignment.Center },
                };
                marker.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
                canvas.Children.Add(marker);
                _markers.Add(unit.Id, marker);
            }
            if (Selected == null && unit.Owner == owner) Selected = unit.Id;
            marker.BorderColor = unit.Id == Selected ? Color.Yellow : unit.FrontContacts.Length > 0 ? Color.Orange : Color.White;
            marker.BackgroundColor = unit.Owner == owner ? new Color(25, 59, 129) : new Color(146, 44, 54);
            if (Project(unit.Longitude, unit.Latitude) is not { } position || !Visible(position))
            {
                marker.Visibility = Visibility.Collapsed;
                continue;
            }
            marker.Visibility = Visibility.Visible;
            marker.SetCanvasRelativePosition(new Vector3(position, 0));
            if (unit.Owner != owner || overPanel || !input.IsMouseButtonPressed(MouseButton.Left)) continue;
            var distance = ((input.MousePosition - position) * new Vector2(canvas.ActualWidth, canvas.ActualHeight)).LengthSquared();
            if (distance <= nearest)
            {
                clicked = unit.Id;
                nearest = distance;
            }
        }
        if (clicked != null) Selected = clicked;
        var count = 0;
        foreach (var unit in units)
        {
            if (unit.FrontContacts.Length == 0 || Project(unit.Longitude, unit.Latitude) is not { } a) continue;
            foreach (var id in unit.FrontContacts)
            {
                if (id <= unit.Id || units.FirstOrDefault(u => u.Id == id) is not { } other ||
                    Project(other.Longitude, other.Latitude) is not { } b) continue;
                var middle = (a + b) / 2;
                var offset = new Vector2(a.Y - b.Y, b.X - a.X);
                if (offset.LengthSquared() < 1e-10f) offset = Vector2.UnitY;
                offset.Normalize();
                for (var i = -4; i <= 4; i++)
                {
                    var dot = middle + offset * (0.006f * i);
                    if (Visible(dot)) PlaceDot(count++, dot, Color.Orange);
                }
            }
        }
        if (units.FirstOrDefault(u => u.Id == Selected) is { Moving: true } selected)
        {
            var previous = Project(selected.Longitude, selected.Latitude);
            var size = new Vector2(canvas.ActualWidth, canvas.ActualHeight);
            foreach (var end in selected.Route)
            {
                var next = Project(end.Longitude, end.Latitude);
                if (next is { } to)
                {
                    var from = previous ?? to;
                    var steps = Math.Clamp((int)(((to - from) * size).Length() / 10), 1, 256);
                    for (var i = 1; i <= steps; i++)
                    {
                        var dot = Vector2.Lerp(from, to, (float)i / steps);
                        if (Visible(dot)) PlaceDot(count++, dot, Color.Yellow);
                    }
                }
                previous = next;
            }
        }
        for (var i = count; i < _dots.Count; i++) _dots[i].Visibility = Visibility.Collapsed;
        return clicked != null;

        Vector2? Project(double longitude, double latitude)
        {
            var normal = GeoProjection.ToUnitSphere((float)longitude, (float)latitude);
            if (Vector3.Dot(eye, normal) <= radius) return null;
            var point = Vector3.TransformCoordinate(orbit.Target.Center + normal * radius, orbit.Camera.ViewProjectionMatrix);
            return new Vector2(0.5f + point.X / 2, 0.5f - point.Y / 2);
        }

        static bool Visible(Vector2 point) => point.X is > 0 and < 1 && point.Y is > 0 and < 1;
    }

    private void PlaceDot(int index, Vector2 position, Color color)
    {
        if (index == _dots.Count)
        {
            var dot = new Border { Width = 4, Height = 4 };
            dot.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
            canvas.Children.Insert(0, dot);
            _dots.Add(dot);
        }
        _dots[index].Visibility = Visibility.Visible;
        _dots[index].BackgroundColor = color;
        _dots[index].SetCanvasRelativePosition(new Vector3(position, 0));
    }
}
