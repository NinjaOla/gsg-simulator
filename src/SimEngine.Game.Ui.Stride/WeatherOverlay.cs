using SimEngine.Contracts;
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
    private readonly WeatherRegion[] _regions;
    private readonly Vector3[] _stations;
    private readonly ClimateOverlay? _climate;
    private readonly EnvironmentMap? _map;
    private static readonly Vector3 Gulf = GeoProjection.ToUnitSphere(-92, 26);

    private readonly GraphicsDevice _device;
    private readonly ModelComponent _earth;
    private readonly GlobeSurface.BackdropPixel[] _backdrop;
    private readonly TextBlock _title;
    private readonly TextBlock _details;
    private readonly TextBlock _help;
    private readonly StackPanel _scale = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock[] _readings;
    private readonly Border[] _markers;
    private readonly WeatherDay[] _days = new WeatherDay[EarthExamples.Regions.Length];
    private readonly int[] _values;
    private readonly int[] _pixelCells;
    private readonly int[] _cellValues;
    private Color[]? _pixels;
    private Texture? _texture;
    private Material? _material;
    private MapMode _layer;
    private bool IsTemperature => _layer is MapMode.Temperature or MapMode.PhysicsTemperature or MapMode.SurfaceTemperature;
    private bool IsPhysics => _layer is MapMode.PhysicsTemperature or MapMode.PhysicsWeather;
    private DateOnly? _shownDate;
    private DateTimeOffset _preview = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private EarthTemperature? _shown;
    private EarthWeather? _sample;
    private int _focus = -1;

    public Border Panel { get; }
    public MapModePanel Modes { get; }

    public WeatherOverlay(GraphicsDevice device, ModelComponent earth, GlobeSurface.BackdropPixel[] backdrop,
        SpriteFont font, Canvas labels, ClimateOverlay? climate, EnvironmentMap? map)
    {
        _climate = climate;
        _map = map;
        Modes = new MapModePanel(font, climate is not null, map?.Simulation.ClimateBaseline ?? true,
            map?.Simulation.PhysicsFirst ?? false, map?.Planet != null);
        _regions = map is null ? [.. EarthExamples.Regions] : [.. map.Stations.Select(map.Region)];
        _stations = _regions.Select(r => GeoProjection.ToUnitSphere(r.LongitudeE6 / 1_000_000f, r.LatitudeE6 / 1_000_000f)).ToArray();
        _readings = new TextBlock[_regions.Length];
        _markers = new Border[_regions.Length];
        _values = new int[_regions.Length];
        _cellValues = new int[map?.WeatherCells.Length ?? 0];
        _pixelCells = new int[backdrop.Length];
        if (map != null && _cellValues.Length > 0)
        {
            for (var i = 0; i < backdrop.Length; i++)
                _pixelCells[i] = map.WeatherCellIndex((i % Width + 0.5) * 360 / Width,
                    90 - (i / Width + 0.5) * 180 / Height);
        }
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
        Panel.Visibility = Visibility.Collapsed;
    }

    public void Update(InputManager input, CommandList commands, GlobeOrbitCameraController orbit,
        DateTimeOffset? sessionTime, TimeSpan tickDuration, WeatherSummary? summary, bool showUiText)
    {
        var visible = !orbit.InOverview && orbit.Target.IsHome;
        Modes.Update(input, visible);
        if (Modes.Selected != _layer)
            SetLayer(Modes.Selected, sessionTime is null);
        var showWeather = visible && _layer is not (MapMode.Off or MapMode.Climate);
        Panel.Visibility = showWeather && showUiText ? Visibility.Visible : Visibility.Collapsed;
        if (!showWeather)
        {
            foreach (var marker in _markers)
                marker.Visibility = Visibility.Collapsed;
            return;
        }
        if (sessionTime is null)
        {
            if (input.IsKeyPressed(Keys.N))
                _preview = _preview.AddDays(1);
            if (_layer == MapMode.Temperature && input.IsKeyPressed(Keys.H))
                _preview = _preview.AddHours(1);
        }
        if (_regions.Length > 0 && input.IsKeyPressed(Keys.F))
        {
            _focus = (_focus + 1) % _regions.Length;
            var location = _regions[_focus];
            orbit.FocusLocation(location.LongitudeE6 / 1_000_000f, location.LatitudeE6 / 1_000_000f);
            for (var i = 0; i < _markers.Length; i++)
                _markers[i].BackgroundColor = _readings[i].TextColor = i == _focus ? _help.TextColor : Color.White;
        }
        PositionMarkers(orbit);

        var surface = _layer == MapMode.SurfaceTemperature;
        var time = new EarthTemperature(sessionTime ?? _preview,
            IsTemperature && !surface ? tickDuration : TimeSpan.FromDays(1), _map?.Planet,
            summary?.Grid?.Thermal?.Epoch ?? default) { YearDays = _map?.YearDays ?? WeatherSim.YearPart.Earth };
        if (_shown == time && _shownDate == summary?.Date)
            return;

        var interval = surface ? "daily close" : time.UtcHour is { } hour ? $"{hour:D2}:00 UTC" :
            IsTemperature ? "daily mean" : "daily total";
        var comparison = IsPhysics && _map?.Simulation.ClimateBaseline == true;
        var selectedGrid = comparison ? summary?.PhysicsComparison : summary?.Grid;
        if (_map is null)
            UpdatePreview(time, interval);
        else if (summary is not null)
        {
            var coverage = "Session stations / illustrative background";
            if (comparison && selectedGrid == null)
                throw new InvalidDataException("Missing physics comparison grid.");
            if (selectedGrid is { } grid)
            {
                var count = _cellValues.Length;
                if (grid.TemperatureC10.Length != count || grid.PrecipitationMm10.Length != count || grid.SoilMm10.Length != count ||
                    _map.Planet != null && grid.Thermal?.SurfaceC10.Length != count)
                    throw new InvalidDataException("Weather grid does not match the local climate map.");
                for (var i = 0; i < count; i++)
                    _cellValues[i] = surface ? grid.Thermal!.SurfaceC10[i] : IsTemperature
                        ? time.TemperatureC10(_map.Region(_map.WeatherCells[i]), grid.TemperatureC10[i],
                            grid.SoilMm10[i], grid.PrecipitationMm10[i] > 0)
                        : grid.PrecipitationMm10[i];
                coverage = $"{count:N0} simulated land and ocean cells";
            }
            _details.Text = $"{coverage}\n{summary.Date:yyyy-MM-dd}  {interval}" +
                (!comparison && summary.GulfHurricaneDay > 0 ? "\nGulf of Mexico: hurricane" : "");
            foreach (var s in summary.Stations)
            {
                var i = _map.Stations.IndexOf(s.CellId);
                var precipitation = s.RainMm10 + s.SnowfallMm10;
                _values[i] = comparison || surface ? _cellValues[_map.WeatherCells.IndexOf(s.CellId)] : IsTemperature
                    ? time.TemperatureC10(_regions[i], s.TemperatureC10, s.SoilMm10, precipitation > 0)
                    : precipitation;
                _readings[i].Text = $"{_regions[i].Name}   {_values[i] / 10m:F1} {(IsTemperature ? "C" : "mm")}   {(comparison ? "" : s.Hazards)}";
            }
        }
        else
        {
            _details.Text = "Waiting for station readings";
            return;
        }
        _shown = time;
        _shownDate = summary?.Date;
        _pixels ??= new Color[Width * Height];
        _texture ??= Texture.New2D(_device, Width, Height, PixelFormat.R8G8B8A8_UNorm_SRgb);
        _material ??= Material.New(_device, new MaterialDescriptor
        {
            Attributes = { Emissive = new MaterialEmissiveMapFeature { EmissiveMap = new ComputeTextureColor(_texture) } },
        });
        Paint(_pixels, time, IsPhysics ? 0 : summary?.GulfHurricaneDay ?? _sample?.GulfHurricaneDay ?? 0, selectedGrid != null);
        if (_layer == MapMode.PhysicsWeather && _map != null && selectedGrid?.Thermal?.Atmosphere is { } air)
        {
            if (air.EastMs10.Length != _cellValues.Length || air.NorthMs10.Length != _cellValues.Length)
                throw new InvalidDataException("Wind grid does not match the local climate map.");
            void Mark(int pixel) => _pixels[pixel] = Color.White;
            for (var i = 0; i < _cellValues.Length; i++)
                WindOverlay.Draw(Width, Height, _map.Cell(_map.WeatherCells[i]), air.EastMs10[i], air.NorthMs10[i], Mark);
        }
        _texture.SetData(commands, _pixels);
        _earth.Materials[0] = _material;
    }

    private void UpdatePreview(EarthTemperature time, string interval)
    {
        var date = time.Date;
        if (_sample is null || date.DayNumber < _sample.NextDate.DayNumber - 1 ||
            date.DayNumber - _sample.NextDate.DayNumber > 366)
            _sample = new EarthWeather(EarthExamples.Regions, new DateOnly(date.Year, 1, 1), 7);
        while (_sample.NextDate <= date)
            _sample.Step().CopyTo(_days);

        _details.Text = $"Illustrative  /  {date:yyyy-MM-dd}  {interval}" +
            (_sample.GulfHurricaneDay > 0 ? "\nGulf of Mexico: hurricane" : "");
        for (var i = 0; i < _days.Length; i++)
        {
            var day = _days[i];
            _values[i] = _layer == MapMode.Temperature ? time.TemperatureC10(EarthExamples.Regions[i], day) :
                day.RainMm10 + day.SnowfallMm10;
            var value = $"{_values[i] / 10m:F1} {(_layer == MapMode.Temperature ? "C" : "mm")}";
            var hazard = day.HurricaneExposure ? "coastal warning" : day.Snowstorm ? "snowstorm" :
                day.Drought ? "drought" : day.FloodRisk ? "flood risk" : day.Heatwave ? "heatwave" :
                day.ColdSnap ? "cold snap" : day.SnowfallMm10 > 0 ? "snow" : "";
            _readings[i].Text = $"{EarthExamples.Regions[i].Name}   {value}   {hazard}";
        }

    }

    private void PositionMarkers(GlobeOrbitCameraController orbit)
    {
        var camera = orbit.Camera;
        var earth = orbit.Target;
        var eye = camera.Entity.Transform.Position - earth.Center;
        for (var i = 0; i < _stations.Length; i++)
        {
            var normal = _stations[i];
            var point = Vector3.TransformCoordinate(earth.Center + normal * earth.Radius, camera.ViewProjectionMatrix);
            var visible = Vector3.Dot(eye, normal) > earth.Radius && MathF.Abs(point.X) < 1 && MathF.Abs(point.Y) < 1;
            _markers[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
                _markers[i].SetCanvasRelativePosition(new Vector3(0.5f + point.X / 2, 0.5f - point.Y / 2, 0));
        }
    }

    private void SetLayer(MapMode layer, bool standalone)
    {
        _layer = layer;
        _shown = null;
        _scale.Children.Clear();
        _earth.Materials.Remove(0);
        if (layer is MapMode.Off or MapMode.Climate)
        {
            if (layer == MapMode.Climate)
                _climate?.Show();
            return;
        }

        var prefix = IsPhysics ? "Physics-first  /  " : _map?.Simulation.PhysicsFirst == true ? "Baseline  /  " : "";
        _title.Text = layer == MapMode.SurfaceTemperature ? "Surface temperature  /  C" :
            _map?.Planet != null && layer == MapMode.PhysicsWeather ? "Wind direction  /  precip mm per day" :
            _map?.Planet != null && IsTemperature ? "Air temperature  /  C" :
            prefix + (IsTemperature ? "Temperature  /  C" : "Precipitation  /  mm per day");
        _help.Text = "F  Station" + (standalone ? "     N  Day" : "") +
            (standalone && layer == MapMode.Temperature ? "     H  Hour" : "");
        foreach (var (value, tint) in IsTemperature ? Temperature : Precipitation)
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

    private void Paint(Color[] pixels, EarthTemperature time, int hurricaneDay, bool useGrid)
    {
        var date = time.Date;
        var temperature = IsTemperature;
        var rainfall = new EarthRainfall(_shownDate ?? date, hurricaneDay, time.YearDays);
        var palette = temperature ? Temperature : Precipitation;
        var summer = MathF.Sin(MathF.Tau * ((float)WeatherSim.YearPart.Season(date.ToDateTime(default), time.YearDays) - 79) / 365.25f);
        var phase = date.DayNumber % 360 * MathF.Tau / 360;
        for (var y = 0; y < Height; y++)
        {
            var latitude = 90f - (y + 0.5f) * 180 / Height;
            var band = time.AtLatitude(latitude);
            for (var x = 0; x < Width; x++)
            {
                var index = y * Width + x;
                var longitude = (x + 0.5f) * 360 / Width;
                var p = GeoProjection.ToUnitSphere(longitude, latitude);
                var rain = useGrid ? 0 : rainfall.Sample(longitude, latitude, _backdrop[index].Surface);
                var solar = band.Sample(longitude, _backdrop[index].Surface, wet: rain > 0);
                var value = useGrid ? _cellValues[_pixelCells[index]] / 10f : rain;
                if (!useGrid && temperature)
                {
                    var front = MathF.Sin(8 * p.X + 13 * p.Y + 5 * p.Z - 4 * phase +
                        2 * MathF.Sin(6 * p.Z + 3 * p.Y + 7 * phase));
                    var wave = MathF.Cos(16 * p.Z - 9 * p.X + 12 * phase);
                    value = 29 - 47 * p.Y * p.Y + 14 * summer * p.Y + 4 * front + 2 * wave + solar.OffsetC10 / 10f;
                }
                var weight = 1f;
                for (var i = 0; !useGrid && i < _stations.Length; i++)
                {
                    var distance = Vector3.DistanceSquared(p, _stations[i]) / 0.012f;
                    if (distance >= 1)
                        continue;
                    var influence = (1 - distance) * (1 - distance) / Math.Max(distance, 0.0001f);
                    value += influence * _values[i] / 10f;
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
                color = Color.Lerp(color, _backdrop[index].Tint, 0.24f);
                if (time.UtcHour.HasValue && solar.SunlightE3 < 150)
                    color = Color.Lerp(color, new Color(10, 16, 40), (150 - solar.SunlightE3) / 500f);
                if (hurricaneDay > 0 && Vector3.DistanceSquared(p, Gulf) is > 0.002f and < 0.004f)
                    color = new Color(255, 41, 129);
                pixels[index] = color;
            }
        }
    }

    public void Dispose() => _texture?.Dispose();
}
