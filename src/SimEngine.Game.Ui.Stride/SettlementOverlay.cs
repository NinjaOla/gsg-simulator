using SimEngine.Game.Packs;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed class SettlementOverlay
{
    private readonly record struct Marker(Vector3 Normal, Settlement Place, Border Dot);
    private readonly List<Marker> _markers = [];
    private readonly Canvas _canvas;
    private readonly TextBlock _label;
    private readonly Border _tip;
    private readonly float _radius;
    private readonly ModelComponent _surface;
    public bool Visible { get; set; } = true;

    public SettlementOverlay(IReadOnlyList<Settlement> places, Canvas canvas, SpriteFont font, float radius, ModelComponent surface)
    {
        _canvas = canvas;
        _radius = radius;
        _surface = surface;
        var ink = new Color(20, 30, 46);
        foreach (var place in places.OrderBy(p => p.Population))
        {
            var dot = new Border
            {
                Name = place.Id, Width = place.Style.Size, Height = place.Style.Size,
                BackgroundColor = GlobeSurface.ParseColor(place.Style.Color),
                BorderColor = ink, BorderThickness = new Thickness(1, 1, 1, 1),
                Visibility = Visibility.Collapsed,
            };
            dot.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
            canvas.Children.Add(dot);
            _markers.Add(new(GeoProjection.ToUnitSphere((float)place.Longitude, (float)place.Latitude), place, dot));
        }
        _label = new TextBlock { Font = font, TextSize = 17, TextColor = Color.White };
        _tip = new Border { Content = _label, BackgroundColor = ink, Padding = new Thickness(7, 4, 7, 4) };
        canvas.Children.Add(_tip);
    }

    public void Update(GlobeOrbitCameraController orbit, InputManager input)
    {
        var show = Visible && !orbit.InOverview && orbit.Target.IsHome && !_surface.Materials.ContainsKey(0);
        _canvas.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        var eye = orbit.Camera.Entity.Transform.Position - orbit.Target.Center;
        var mouse = input.MousePosition;
        var nearest = float.PositiveInfinity;
        Settlement? hovered = null;
        foreach (var (normal, place, dot) in _markers)
        {
            if (orbit.Zoom < place.Style.MinZoom || Vector3.Dot(eye, normal) <= _radius)
            {
                dot.Visibility = Visibility.Collapsed;
                continue;
            }
            var point = Vector3.TransformCoordinate(orbit.Target.Center + normal * _radius, orbit.Camera.ViewProjectionMatrix);
            if (MathF.Abs(point.X) >= 1 || MathF.Abs(point.Y) >= 1)
            {
                dot.Visibility = Visibility.Collapsed;
                continue;
            }
            var x = 0.5f + point.X / 2;
            var y = 0.5f - point.Y / 2;
            dot.Visibility = Visibility.Visible;
            dot.SetCanvasRelativePosition(new Vector3(x, y, 0));
            var delta = new Vector2((mouse.X - x) * _canvas.ActualWidth, (mouse.Y - y) * _canvas.ActualHeight);
            var distance = delta.LengthSquared();
            var radius = place.Style.Size * 0.5f + 3;
            if (distance <= radius * radius && distance <= nearest)
            {
                nearest = distance;
                hovered = place;
            }
        }

        _tip.Visibility = Visibility.Collapsed;
        if (hovered == null || input.IsMouseButtonDown(MouseButton.Right)) return;
        var year = hovered.PopulationYear is { } date ? $" ({date})" : "";
        _label.Text = $"{hovered.Name}   {hovered.Population:N0} residents{year}";
        _tip.SetCanvasPinOrigin(new Vector3(mouse.X > 0.6f ? 1 : 0, mouse.Y > 0.1f ? 1 : 0, 0));
        _tip.SetCanvasRelativePosition(new Vector3(mouse.X, mouse.Y + (mouse.Y > 0.1f ? -0.02f : 0.02f), 0));
        _tip.Visibility = Visibility.Visible;
    }
}
