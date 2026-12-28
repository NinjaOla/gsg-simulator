using SimEngine.Client;
using SimEngine.Contracts;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed class UnitOverlay(SessionStateCache state, string playerId, Canvas canvas, SpriteFont font, float radius)
{
    private readonly Dictionary<uint, Border> _markers = [];
    public uint? Selected { get; private set; }

    public bool Update(GlobeOrbitCameraController orbit, InputManager input, bool overPanel)
    {
        canvas.Visibility = !orbit.InOverview && orbit.Target.IsHome ? Visibility.Visible : Visibility.Collapsed;
        if (canvas.Visibility != Visibility.Visible) return false;
        var owner = state.GetControlledCountry(playerId)?.ControllableEntityId;
        var units = state.Units;
        if (input.IsKeyPressed(Keys.N))
        {
            var owned = units.Where(u => u.Owner == owner).Select(u => u.Id).ToArray();
            if (owned.Length > 0) Selected = owned[(Array.IndexOf(owned, Selected ?? 0) + 1) % owned.Length];
        }
        var eye = orbit.Camera.Entity.Transform.Position - orbit.Target.Center;
        var nearest = 14f * 14f;
        uint? clicked = null;
        foreach (var unit in units)
        {
            if (!_markers.TryGetValue(unit.Id, out var marker))
            {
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
            marker.BorderColor = unit.Id == Selected ? Color.Yellow : Color.White;
            marker.BackgroundColor = unit.Owner == owner ? new Color(25, 59, 129) : new Color(71, 71, 71);
            var normal = GeoProjection.ToUnitSphere((float)unit.Longitude, (float)unit.Latitude);
            var point = Vector3.TransformCoordinate(orbit.Target.Center + normal * radius, orbit.Camera.ViewProjectionMatrix);
            if (Vector3.Dot(eye, normal) <= radius || MathF.Abs(point.X) >= 1 || MathF.Abs(point.Y) >= 1)
            {
                marker.Visibility = Visibility.Collapsed;
                continue;
            }
            marker.Visibility = Visibility.Visible;
            var position = new Vector2(0.5f + point.X / 2, 0.5f - point.Y / 2);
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
        return clicked != null;
    }
}
