using SimEngine.Telemetry;
using SimEngine.State.Movement;
using Stride.CommunityToolkit.Engine;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Input;
using Stride.UI;

namespace SimEngine.Game.Ui.Stride;

internal sealed class GlobePickScript : SyncScript
{
    public required CameraComponent Camera { get; init; }
    public required GeoJsonProvinceIndex ProvinceIndex { get; init; }
    public GeoJsonProvinceIndex? PhysicalLand { get; init; }
    public float? LandRadius { get; init; }
    public required GlobeOrbitCameraController Orbit { get; init; }
    public SettlementOverlay? Settlements { get; init; }
    public UnitOverlay? Units { get; init; }
    public TransportLink? SelectedLink { get; private set; }
    public SettlementOverlay.Place? SelectedPlace { get; private set; }
    /// <summary>A click on one of these is not a click on the globe behind it.</summary>
    public IReadOnlyList<UIElement> Panels { get; set; } = [];
    public bool OverPanel => Panels.Any(p => p.IsVisible && p.MouseOverState != MouseOverState.MouseOverNone);
    public (uint Id, string Name)? SelectedProvince { get; private set; }
    public (double Longitude, double Latitude)? SelectedLocation { get; private set; }
    public bool OnLand { get; private set; }

    public override void Update()
    {
        if (Input is null) return;
        var overPanel = OverPanel;
        var pickedUnit = Units?.Update(Orbit, Input, overPanel) == true;
        var hovered = Settlements?.Update(Orbit, Input, overPanel || pickedUnit);
        if (pickedUnit)
        {
            SelectedLink = null;
            SelectedLocation = null;
            SelectedPlace = null;
            SelectedProvince = null;
            return;
        }
        if (!Input.IsMouseButtonPressed(MouseButton.Left) || overPanel)
        {
            return;
        }

        UiTelemetry.RecordAction("stride", "Pick globe");
        var ray = Camera.GetPickRay(Input.MousePosition);
        if (Orbit.InOverview)
        {
            var nearest = float.PositiveInfinity;
            for (var i = 0; i < Orbit.Targets.Count; i++)
            {
                var globe = Orbit.Targets[i];
                if (TryIntersectSphere(ray, globe.Center, globe.Radius, out var hit))
                {
                    var distance = Vector3.DistanceSquared(hit, ray.Position);
                    if (distance < nearest)
                    {
                        nearest = distance;
                        Orbit.Focus(i);
                    }
                }
            }
            return;
        }
        var target = Orbit.Target;
        var radius = target.IsHome ? LandRadius ?? target.Radius : target.Radius;
        var hitSurface = TryIntersectSphere(ray, target.Center, radius, out var hitPoint);
        if (!hitSurface && hovered == null)
        {
            return;
        }

        var (lon, lat) = GeoProjection.ToLonLat(hitPoint - target.Center);
        if (hovered is { Area: false })
            (lon, lat) = ((float)hovered.Longitude, (float)hovered.Latitude);
        SelectedPlace = hovered;
        if (target.Body is { IsHome: false } body)
        {
            Console.WriteLine($"Pick lon/lat=({lon:F4},{lat:F4}) province={body.Name} [{body.Gateway.Value}]");
            return;
        }
        var result = ProvinceIndex.Lookup(lon, lat);
        SelectedLocation = (lon, lat);
        SelectedLink = Units?.NearestLink(lon, lat);
        SelectedProvince = result.IsInside && uint.TryParse(result.Id, out var id) ? (id, result.Name) : null;
        OnLand = result.IsInside || PhysicalLand?.Lookup(lon, lat).IsInside == true;

        var mode = result.IsInside ? "inside" : "nearest";
        var message =
            $"Pick lon/lat=({lon:F4},{lat:F4}) province={result.Name} [{result.Id}] mode={mode} borderDistDeg={result.BorderDistanceDegrees:F4}";

        Console.WriteLine(message);
    }

    internal static bool TryIntersectSphere(Ray ray, Vector3 center, float radius, out Vector3 hitPoint)
    {
        var m = ray.Position - center;
        var b = Vector3.Dot(m, ray.Direction);
        var c = Vector3.Dot(m, m) - radius * radius;

        if (c > 0f && b > 0f)
        {
            hitPoint = Vector3.Zero;
            return false;
        }

        var discriminant = b * b - c;
        if (discriminant < 0f)
        {
            hitPoint = Vector3.Zero;
            return false;
        }

        var t = -b - MathF.Sqrt(discriminant);
        if (t < 0f)
        {
            t = 0f;
        }

        hitPoint = ray.Position + ray.Direction * t;
        return true;
    }
}


