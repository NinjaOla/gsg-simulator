using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal enum MapMode { Off, Climate, Temperature, Weather, PhysicsTemperature, PhysicsWeather, SurfaceTemperature }

internal sealed class MapModePanel
{
    private readonly List<(MapMode Mode, Border Box)> _boxes = [];
    private readonly bool _hasClimate;
    public Border Panel { get; }
    public MapMode Selected { get; private set; }

    public MapModePanel(SpriteFont font, bool hasClimate, bool baseline = true, bool physics = false, bool thermal = false)
    {
        _hasClimate = hasClimate;
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        Panel = new Border
        {
            Content = stack, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 20, 20), Padding = new Thickness(14, 10, 14, 10),
            BackgroundColor = new Color(9, 20, 38, 235), CanBeHitByUser = true,
        };
        stack.Children.Add(new TextBlock { Font = font, Text = "Map modes", TextSize = 20, TextColor = Color.White });
        if (hasClimate)
            Add(MapMode.Climate, "Climate   W");
        if (baseline)
        {
            Add(MapMode.Temperature, physics ? "Baseline temp" : "Temperature");
            Add(MapMode.Weather, physics ? "Baseline precip" : "Weather");
        }
        if (physics)
        {
            Add(MapMode.PhysicsTemperature, thermal ? "Air temperature" : "Physics temp");
            if (thermal) Add(MapMode.SurfaceTemperature, "Surface temp");
            Add(MapMode.PhysicsWeather, thermal ? "Wind + precip" : "Physics precip");
        }

        void Add(MapMode mode, string label)
        {
            var box = new Border
            {
                Width = 16, Height = 16, BorderThickness = new Thickness(2, 2, 2, 2),
                BorderColor = new Color(177, 204, 230), Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _boxes.Add((mode, box));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Width = 165 };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Font = font, Text = label, TextSize = 18, TextColor = Color.White });
            var button = new Button { Content = row, SizeToContent = true, Padding = new Thickness(0, 5, 0, 5) };
            button.Click += (_, _) => Toggle(mode);
            stack.Children.Add(button);
        }
    }

    public void Update(InputManager input, bool visible)
    {
        Panel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible && input.IsKeyPressed(Keys.W))
            Toggle(_hasClimate ? MapMode.Climate : Selected switch
            {
                MapMode.Off => MapMode.Temperature,
                MapMode.Temperature => MapMode.Weather,
                _ => MapMode.Off,
            });
    }

    private void Toggle(MapMode mode)
    {
        Selected = Selected == mode ? MapMode.Off : mode;
        foreach (var (option, box) in _boxes)
            box.BackgroundColor = Selected == option ? new Color(248, 205, 103) : Color.Transparent;
    }
}
