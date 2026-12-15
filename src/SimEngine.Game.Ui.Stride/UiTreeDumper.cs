#if DEBUG
using System.Text.Json;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Input;
using Stride.Rendering;
using Stride.UI;
using Stride.UI.Controls;

namespace SimEngine.Game.Ui.Stride;

internal sealed class UiTreeDumper : SyncScript
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, MaxDepth = 128 };

    public override void Update()
    {
        if (!Input.IsKeyPressed(Keys.F12))
        {
            return;
        }

        var target = GraphicsDevice.Presenter.BackBuffer;
        var screen = new Vector2(target.Width, target.Height);
        var pages = SceneSystem.SceneInstance.SelectMany(e => e.GetAll<UIComponent>())
            .Where(c => c.Enabled && c.Page?.RootElement != null)
            .Select(c => new
            {
                entity = c.Entity.Name,
                fullScreen = c.IsFullScreen,
                root = Node(c.Page.RootElement, Resolution(c, screen), screen, c.IsFullScreen, true),
            });
        var json = JsonSerializer.Serialize(new { width = target.Width, height = target.Height, pages }, Options);
        var path = Environment.GetEnvironmentVariable("STRIDE_UI_TREE") ?? "ui-tree.json";
        File.WriteAllText(path + ".tmp", json);
        File.Move(path + ".tmp", path, true);
    }

    private static Vector2 Resolution(UIComponent component, Vector2 screen)
    {
        var size = component.Resolution;
        return component.ResolutionStretch switch
        {
            ResolutionStretch.FixedWidthAdaptableHeight => new(size.X, size.X * screen.Y / screen.X),
            ResolutionStretch.FixedHeightAdaptableWidth => new(size.Y * screen.X / screen.Y, size.Y),
            _ => new(size.X, size.Y),
        };
    }

    private static Dictionary<string, object?> Node(UIElement element, Vector2 resolution, Vector2 screen,
        bool fullScreen, bool parentVisible)
    {
        var visible = parentVisible && element.IsVisible;
        var node = new Dictionary<string, object?>
        {
            ["type"] = element.GetType().Name,
            ["name"] = element.Name,
            ["visibility"] = element.Visibility.ToString(),
            ["effectivelyVisible"] = visible,
            ["enabled"] = element.IsEnabled,
            ["opacity"] = element.Opacity,
            ["hitTestable"] = element.CanBeHitByUser,
            ["text"] = element switch { TextBlock text => text.Text, EditText field => field.Text, _ => null },
        };

        if (fullScreen)
        {
            // Stride's world matrix positions the element centre relative to the page centre.
            var scale = screen / resolution;
            var matrix = element.WorldMatrix;
            var cx = matrix.M41 * scale.X + screen.X / 2;
            var cy = matrix.M42 * scale.Y + screen.Y / 2;
            var width = element.ActualWidth * Math.Abs(matrix.M11) * scale.X;
            var height = element.ActualHeight * Math.Abs(matrix.M22) * scale.Y;
            node["pixels"] = new
            {
                x = (int)(cx - width / 2), y = (int)(cy - height / 2),
                width = (int)width, height = (int)height,
                centerX = (int)cx, centerY = (int)cy,
            };
        }

        node["children"] = element.VisualChildren.Select(child => Node(child, resolution, screen, fullScreen, visible));
        return node;
    }
}
#endif
