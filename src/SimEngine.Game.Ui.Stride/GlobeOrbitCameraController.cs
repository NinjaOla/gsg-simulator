using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Input;

namespace SimEngine.Game.Ui.Stride;

internal sealed class GlobeOrbitCameraController : SyncScript
{
    public required CameraComponent Camera { get; init; }
    public required float GlobeRadius { get; init; }

    private const float InitialYaw = 0.3f;
    private const float InitialPitch = 0.6f;
    private float yaw = InitialYaw;
    private float pitch = InitialPitch;
    private float zoom = 1f;

    public override void Update()
    {
        var bounds = Game.Window.ClientBounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var aspect = (float)bounds.Width / bounds.Height;
        var halfHeight = MathF.Tan(MathUtil.DegreesToRadians(Camera.VerticalFieldOfView) / 2f);
        // Fit the sphere's tangent cone inside the shorter dimension, leaving room for the HUD.
        var halfAngle = MathF.Atan(0.76f * halfHeight * Math.Min(1f, aspect));
        var fitDistance = GlobeRadius / MathF.Sin(halfAngle);
        var keys = (Input.IsKeyDown(Keys.PageUp) ? 1 : 0) - (Input.IsKeyDown(Keys.PageDown) ? 1 : 0);
        var steps = Input.MouseWheelDelta + keys * 8f * (float)Game.UpdateTime.Elapsed.TotalSeconds;
        zoom = Math.Clamp(zoom * MathF.Pow(1.2f, steps), 0.5f, 48f);
        if (Input.IsKeyPressed(Keys.Home))
        {
            zoom = 1f;
            yaw = InitialYaw;
            pitch = InitialPitch;
        }

        var altitude = (fitDistance - GlobeRadius) / zoom;
        if (Input.IsMouseButtonDown(MouseButton.Right))
        {
            var delta = Input.MouseDelta;
            var sensitivity = 2f * halfHeight * altitude / GlobeRadius;
            yaw -= delta.X * aspect * sensitivity;
            pitch = Math.Clamp(pitch + delta.Y * sensitivity, -1.56f, 1.56f);
        }

        var eye = GeoProjection.ToUnitSphere(MathUtil.RadiansToDegrees(yaw), MathUtil.RadiansToDegrees(pitch))
            * (GlobeRadius + altitude);
        Entity.Transform.Position = eye;

        var view = Matrix.LookAtRH(eye, Vector3.Zero, Vector3.UnitY);
        var world = Matrix.Invert(view);
        Entity.Transform.Rotation = Quaternion.RotationMatrix(world);
    }
}


