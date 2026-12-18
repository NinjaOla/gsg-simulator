using SimEngine.Game.Weather;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Input;
using Stride.Rendering;
using Stride.Rendering.Materials;
using Stride.Rendering.Materials.ComputeColors;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed class WeatherOverlay : IDisposable
{
    public const int Width = 512;
    public const int Height = Width / 2;

    private enum Layer { Off, Temperature, Precipitation }

    private static readonly (float Value, Color Tint)[] Temperature =
    [
        (-20, new(83, 73, 194)), (-10, new(43, 131, 245)), (0, new(92, 220, 247)),
        (10, new(52, 204, 148)), (20, new(249, 222, 92)), (30, new(255, 133, 47)), (40, new(222, 52, 74)),
    ];
    private static readonly (float Value, Color Tint)[] Precipitation =
    [
        (0, new(36, 44, 70)), (1, new(55, 118, 197)), (5, new(39, 214, 228)),
        (10, new(83, 226, 117)), (20, new(255, 221, 81)), (30, new(255, 101, 73)), (50, new(231, 76, 213)),
    ];
    private static readonly (float Lon, float Lat)[] Locations = EarthExamples.Regions.Select(r => r.Name switch
    {
        "Bergen" => (5.33f, 60.37f),
        "Oslo" => (10.72f, 59.93f),
        "Bangkok" => (100.55f, 13.72f),
        "Singapore" => (103.98f, 1.37f),
        "New Orleans" => (-90.25f, 29.98f),
        _ => throw new InvalidOperationException($"Missing weather location: {r.Name}"),
    }).ToArray();
    private static readonly Vector3[] Stations = Locations.Select(p => GeoProjection.ToUnitSphere(p.Lon, p.Lat)).ToArray();
    private static readonly Vector3 Gulf = GeoProjection.ToUnitSphere(-92, 26);

    private readonly GraphicsDevice _device;
    private readonly ModelComponent _earth;
    private readonly Color[] _backdrop;
    private readonly TextBlock _title;
    private readonly TextBlock _details;
    private readonly TextBlock _help;
    private readonly StackPanel _scale = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock[] _readings = new TextBlock[Stations.Length];
    private readonly Border[] _markers = new Border[Stations.Length];
    private readonly WeatherDay[] _days = new WeatherDay[Stations.Length];
    private Color[]? _pixels;
    private Texture? _texture;
    private Material? _material;
    private Layer _layer;
    private DateOnly _preview = new(2024, 1, 1);
    private DateOnly? _shown;
    private EarthWeather? _sample;
    private int _focus = -1;

    public Border Panel { get; }

    public WeatherOverlay(GraphicsDevice device, ModelComponent earth, Color[] backdrop, SpriteFont font, Canvas labels)
    {
        _device = device;
        _earth = earth;
        _backdrop = backdrop;
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        Panel = new Border
        {
            Content = stack,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(20, 0, 0, 20),
            Padding = new Thickness(14, 10, 14, 10),
            BackgroundColor = new Color(9, 20, 38, 235),
        };
        TextBlock AddLine(int size, Color color)
        {
            var line = new TextBlock { Font = font, TextSize = size, TextColor = color };
            stack.Children.Add(line);
            return line;
        }

        _title = AddLine(20, Color.White);
        _details = AddLine(16, new Color(177, 204, 230));
        stack.Children.Add(_scale);
        for (var i = 0; i < _readings.Length; i++)
        {
            _readings[i] = AddLine(17, Color.White);
            var marker = new Border
            {
                Width = 10,
                Height = 10,
                BorderThickness = new Thickness(2, 2, 2, 2),
                BorderColor = Color.Black,
                BackgroundColor = Color.White,
                Visibility = Visibility.Collapsed,
            };
            marker.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
            labels.Children.Add(marker);
            _markers[i] = marker;
        }
        _help = AddLine(16, new Color(248, 205, 103));
        SetLayer(Layer.Off, false);
    }

    public void Update(InputManager input, CommandList commands, GlobeOrbitCameraController orbit, DateOnly? sessionDate)
    {
        var visible = !orbit.InOverview && orbit.Target.Body is not { Id: not "earth" };
        Panel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible && input.IsKeyPressed(Keys.W))
            SetLayer(_layer == Layer.Precipitation ? Layer.Off : _layer + 1, sessionDate is null);
        if (!visible || _layer == Layer.Off)
        {
            foreach (var marker in _markers)
                marker.Visibility = Visibility.Collapsed;
            return;
        }
        if (sessionDate is null && input.IsKeyPressed(Keys.N))
            _preview = _preview.AddDays(1);
        if (input.IsKeyPressed(Keys.F))
        {
            _focus = (_focus + 1) % Locations.Length;
            var location = Locations[_focus];
            orbit.FocusLocation(location.Lon, location.Lat);
            for (var i = 0; i < _markers.Length; i++)
                _markers[i].BackgroundColor = _readings[i].TextColor = i == _focus ? _help.TextColor : Color.White;
        }
        PositionMarkers(orbit);

        var date = sessionDate ?? _preview;
        if (_shown == date)
            return;

        // An isolated, fixed-seed illustration, never a source of session state.
        if (_sample is null || date.DayNumber < _sample.NextDate.DayNumber - 1 ||
            date.DayNumber - _sample.NextDate.DayNumber > 366)
            _sample = new EarthWeather(EarthExamples.Regions, new DateOnly(date.Year, 1, 1), 7);
        while (_sample.NextDate <= date)
            _sample.Step().CopyTo(_days);

        _shown = date;
        _details.Text = $"Illustrative  /  {date:yyyy-MM-dd}" +
            (_sample.GulfHurricaneDay > 0 ? "\nGulf of Mexico: hurricane" : "");
        for (var i = 0; i < _days.Length; i++)
        {
            var day = _days[i];
            var value = _layer == Layer.Temperature ? $"{day.TemperatureC10 / 10m:F1} C" :
                $"{(day.RainMm10 + day.SnowfallMm10) / 10m:F1} mm";
            var hazard = day.HurricaneExposure ? "coastal warning" : day.Snowstorm ? "snowstorm" :
                day.Drought ? "drought" : day.FloodRisk ? "flood risk" : day.Heatwave ? "heatwave" :
                day.ColdSnap ? "cold snap" : day.SnowfallMm10 > 0 ? "snow" : "";
            _readings[i].Text = $"{EarthExamples.Regions[i].Name}   {value}   {hazard}";
        }

        _pixels ??= new Color[Width * Height];
        _texture ??= Texture.New2D(_device, Width, Height, PixelFormat.R8G8B8A8_UNorm_SRgb);
        _material ??= Material.New(_device, new MaterialDescriptor
        {
            Attributes = { Emissive = new MaterialEmissiveMapFeature { EmissiveMap = new ComputeTextureColor(_texture) } },
        });
        Paint(_pixels, date, _sample.GulfHurricaneDay > 0);
        _texture.SetData(commands, _pixels);
        _earth.Materials[0] = _material;
    }

    private void PositionMarkers(GlobeOrbitCameraController orbit)
    {
        var camera = orbit.Camera;
        var earth = orbit.Target;
        var eye = camera.Entity.Transform.Position - earth.Center;
        for (var i = 0; i < Stations.Length; i++)
        {
            var normal = Stations[i];
            var point = Vector3.TransformCoordinate(earth.Center + normal * earth.Radius, camera.ViewProjectionMatrix);
            var visible = Vector3.Dot(eye, normal) > earth.Radius && MathF.Abs(point.X) < 1 && MathF.Abs(point.Y) < 1;
            _markers[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
                _markers[i].SetCanvasRelativePosition(new Vector3(0.5f + point.X / 2, 0.5f - point.Y / 2, 0));
        }
    }

    private void SetLayer(Layer layer, bool standalone)
    {
        _layer = layer;
        _shown = null;
        _scale.Children.Clear();
        var active = layer != Layer.Off;
        _details.Visibility = _scale.Visibility = _help.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        foreach (var line in _readings)
            line.Visibility = _details.Visibility;
        if (!active)
        {
            _title.Text = "W   Weather preview";
            _earth.Materials.Remove(0);
            return;
        }

        _title.Text = layer == Layer.Temperature ? "Temperature  /  C" : "Precipitation  /  mm per day";
        _help.Text = "W  Layer     F  Station" + (standalone ? "     N  Day" : "");
        foreach (var (value, tint) in layer == Layer.Temperature ? Temperature : Precipitation)
        {
            _scale.Children.Add(new TextBlock
            {
                Font = _title.Font,
                Width = 36,
                TextSize = 15,
                TextAlignment = TextAlignment.Center,
                Text = $"{value}",
                BackgroundColor = tint,
                TextColor = tint.G < 135 ? Color.White : Color.Black,
            });
        }
    }

    private void Paint(Color[] pixels, DateOnly date, bool hurricane)
    {
        var temperature = _layer == Layer.Temperature;
        var palette = temperature ? Temperature : Precipitation;
        var summer = MathF.Sin(MathF.Tau * (date.DayOfYear - 80) / 365.25f);
        var phase = date.DayNumber % 360 * MathF.Tau / 360;
        for (var y = 0; y < Height; y++)
        {
            var latitude = 90f - (y + 0.5f) * 180 / Height;
            for (var x = 0; x < Width; x++)
            {
                var index = y * Width + x;
                var p = GeoProjection.ToUnitSphere((x + 0.5f) * 360 / Width, latitude);
                // Smooth, periodic background for places without station data; never interpolate across continents.
                var front = MathF.Sin(8 * p.X + 13 * p.Y + 5 * p.Z - 4 * phase +
                    2 * MathF.Sin(6 * p.Z + 3 * p.Y + 7 * phase));
                var wave = MathF.Cos(16 * p.Z - 9 * p.X + 12 * phase);
                var value = temperature
                    ? 29 - 47 * p.Y * p.Y + 14 * summer * p.Y + 4 * front + 2 * wave
                    : 25 * MathF.Max(0, front + 0.5f * wave - 0.5f) * (1 - 0.6f * MathF.Abs(p.Y));
                var weight = 1f;
                for (var i = 0; i < Stations.Length; i++)
                {
                    var distance = Vector3.DistanceSquared(p, Stations[i]) / 0.012f;
                    if (distance >= 1)
                        continue;
                    var influence = (1 - distance) * (1 - distance) / Math.Max(distance, 0.0001f);
                    var day = _days[i];
                    value += influence * (temperature ? day.TemperatureC10 : day.RainMm10 + day.SnowfallMm10) / 10f;
                    weight += influence;
                }
                value /= weight;
                var color = palette[0].Tint;
                for (var i = 1; i < palette.Length && value > palette[i - 1].Value; i++)
                {
                    var low = palette[i - 1];
                    var high = palette[i];
                    color = Color.Lerp(low.Tint, high.Tint, Math.Min(1, (value - low.Value) / (high.Value - low.Value)));
                }
                color = Color.Lerp(color, _backdrop[index], 0.24f);
                if (hurricane && Vector3.DistanceSquared(p, Gulf) is > 0.002f and < 0.004f)
                    color = new Color(255, 41, 129);
                pixels[index] = color;
            }
        }
    }

    public void Dispose() => _texture?.Dispose();
}
