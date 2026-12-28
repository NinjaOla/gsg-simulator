using SimEngine.Game.Worlds;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;

namespace SimEngine.Game.Ui.Stride;

internal sealed record GlobeTarget(Vector3 Center, float Radius, CelestialBody? Body)
{
    public TextBlock? Label { get; set; }
    public bool IsHome => Body is null or { IsHome: true };
}

internal sealed class GlobeOrbitCameraController : SyncScript
{
    public required CameraComponent Camera { get; init; }
    public required IReadOnlyList<GlobeTarget> Targets { get; init; }
    private int targetIndex;
    public GlobeTarget Target => Targets[targetIndex];
    public float Zoom => Math.Max(zoom, 0.5f);
    public float UnitsPerPixel { get; private set; }
    public bool InOverview => Targets.Count > 1 && zoom < 0.5f;
    public string TargetHelp => Targets.Count == 1 ? "" :
        $"\nTarget: {(InOverview ? "Solar system" : Target.Body!.Name)}   0: Overview   {string.Join("   ", Targets.Take(9).Select((t, i) => $"{i + 1}: {t.Body!.Name}"))}   Tab: cycle";

    private const float OverviewZoom = 0.125f;
    private const float InitialYaw = 0.3f;
    private const float InitialPitch = 0.6f;
    private float yaw = InitialYaw;
    private float pitch = InitialPitch;
    private float zoom = 1f;
    public float ViewportFill { get; init; } = 0.76f;
    public Func<bool>? InputCaptured { get; init; }

    public void Focus(int index)
    {
        targetIndex = index;
        zoom = 1f;
    }

    public void FocusLocation(float longitude, float latitude)
    {
        Focus(0);
        yaw = MathUtil.DegreesToRadians(longitude);
        pitch = MathUtil.DegreesToRadians(latitude);
        zoom = 2.5f;
    }

    public override void Update()
    {
        var bounds = Game.Window.ClientBounds;
        if (bounds.Width <= 0 || bounds.Height <= 0 || InputCaptured?.Invoke() == true)
        {
            return;
        }

        var next = -1;
        if (Input.IsKeyPressed(Keys.Tab))
            next = (targetIndex + 1) % Targets.Count;
        for (var i = 0; i < Math.Min(9, Targets.Count); i++)
            if (Input.IsKeyPressed(Keys.D1 + i) || Input.IsKeyPressed(Keys.NumPad1 + i))
                next = i;

        if (next >= 0)
            Focus(next);
        if (Targets.Count > 1 && (Input.IsKeyPressed(Keys.D0) || Input.IsKeyPressed(Keys.NumPad0)))
            zoom = OverviewZoom;

        var radius = Target.Radius;
        var aspect = (float)bounds.Width / bounds.Height;
        var halfHeight = MathF.Tan(MathUtil.DegreesToRadians(Camera.VerticalFieldOfView) / 2f);
        // Fit the sphere's tangent cone inside the shorter dimension, leaving room for the HUD.
        var halfAngle = MathF.Atan(ViewportFill * halfHeight * Math.Min(1f, aspect));
        var fitDistance = radius / MathF.Sin(halfAngle);
        var keys = (Input.IsKeyDown(Keys.PageUp) ? 1 : 0) - (Input.IsKeyDown(Keys.PageDown) ? 1 : 0);
        var steps = Input.MouseWheelDelta + keys * 8f * (float)Game.UpdateTime.Elapsed.TotalSeconds;
        zoom = Math.Clamp(zoom * MathF.Pow(1.2f, steps), Targets.Count > 1 ? OverviewZoom : 0.5f, 72f);
        if (Input.IsKeyPressed(Keys.Home))
        {
            zoom = 1f;
            yaw = InitialYaw;
            pitch = InitialPitch;
        }

        var altitude = (fitDistance - radius) / Math.Max(zoom, 0.5f);
        UnitsPerPixel = 2 * halfHeight * altitude / bounds.Height;
        if (!InOverview && Input.IsMouseButtonDown(MouseButton.Right))
        {
            var delta = Input.MouseDelta;
            var sensitivity = 2f * halfHeight * altitude / radius;
            yaw -= delta.X * aspect * sensitivity;
            pitch = Math.Clamp(pitch + delta.Y * sensitivity, -1.56f, 1.56f);
        }

        var center = Target.Center;
        var distance = radius + altitude;
        var viewYaw = yaw;
        var viewPitch = pitch;
        if (InOverview)
        {
            // Blend into a common view so the bodies cannot eclipse one another at maximum zoom-out.
            var blend = (0.5f / zoom - 1f) / (0.5f / OverviewZoom - 1f);
            var min = center;
            var max = center;
            foreach (var body in Targets)
            {
                min = Vector3.Min(min, body.Center - Vector3.One * body.Radius);
                max = Vector3.Max(max, body.Center + Vector3.One * body.Radius);
            }
            var extent = (max - min) / 2;
            var fit = extent.Z + Math.Max(extent.X / (0.8f * aspect), extent.Y + extent.Z) / halfHeight;
            center = Vector3.Lerp(center, (min + max) / 2, blend);
            distance = MathUtil.Lerp(distance, fit, blend);
            viewYaw = MathF.IEEERemainder(yaw, MathF.Tau) * (1 - blend);
            viewPitch = MathUtil.Lerp(pitch, 0.8f, blend);
        }
        var eye = GeoProjection.ToUnitSphere(MathUtil.RadiansToDegrees(viewYaw), MathUtil.RadiansToDegrees(viewPitch))
            * distance + center;
        Entity.Transform.Position = eye;

        var view = Matrix.LookAtRH(eye, center, Vector3.UnitY);
        var world = Matrix.Invert(view);
        Entity.Transform.Rotation = Quaternion.RotationMatrix(world);
        Camera.FarClipPlane = Math.Max(200f, distance + 100f);
        // Picking and HUD projection run before Stride's render-time camera update.
        Entity.Transform.UpdateWorldMatrix();
        Camera.Update(aspect);
        foreach (var body in Targets)
        {
            if (body.Label is not { } label)
                continue;
            var point = Vector3.TransformCoordinate(body.Center, view);
            var scale = -2 * point.Z * halfHeight;
            var x = 0.5f + point.X / (scale * aspect);
            var y = 0.52f + (body.Radius - point.Y) / scale;
            var visible = InOverview && point.Z < -body.Radius && x is > 0.04f and < 0.96f && y is > 0.2f and < 0.95f;
            label.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
                label.SetCanvasRelativePosition(new Vector3(x, y, 0));
        }
    }
}


