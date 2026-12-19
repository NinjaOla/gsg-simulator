using SimEngine.Contracts;
using SimEngine.Game.Weather;
using Stride.Engine;
using Stride.Graphics;
using Stride.Rendering;

namespace SimEngine.Game.Ui.Stride;

internal sealed class ClimateOverlay(GraphicsDevice device, ModelComponent earth, GlobePickScript picker,
    EnvironmentMap map) : IDisposable
{
    private Texture? _texture;
    private Material? _material;
    public void Show()
    {
        _texture ??= GlobeSurface.CreateTexture(device, picker.ProvinceIndex, out _, map);
        _material ??= GlobeSurface.CreateMaterial(device, _texture);
        earth.Materials[0] = _material;
    }

    public string Readings(WeatherSummary summary)
    {
        if (picker.SelectedLocation is not { } location)
            return "\nClick land or ocean to track weather and monthly normals";

        var date = summary.Date;
        var i = map.WeatherCellIndex(location.Longitude, location.Latitude);
        var region = map.Region(map.WeatherCells[i]);
        var label = region.Name;
        var normal = region.Months[date.Month - 1];
        if (picker.SelectedProvince is { } province && map.ProvinceRegions.ContainsKey(province.Id))
        {
            label = $"{province.Name}: {map.ProvinceRegions[province.Id]}";
            normal = map.ProvinceNormal(province.Id, date.Month);
        }
        var local = "";
        if (summary.Grid is { } grid)
        {
            local = $"\nCell {map.WeatherCells[i]} daily mean {grid.TemperatureC10[i] / 10m:F1} C   precipitation {grid.PrecipitationMm10[i] / 10m:F1} mm";
        }
        var period = map.WorldId == "world_admin1" ? " (1981-2010)" : "";
        return $"\n{label}\n" +
            $"{date:MMM} normal{period}: {normal.TemperatureC10 / 10m:F1} C   {normal.PrecipitationMm10 / 10m:F1} mm" + local;
    }

    public void Dispose() => _texture?.Dispose();
}
