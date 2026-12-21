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
    private string Legend => map.Planetary ? "\nClimate (W): blue ocean / green land / tan highlands / gold ridge" : "";

    public void Show()
    {
        _texture ??= GlobeSurface.CreateTexture(device, picker.ProvinceIndex, out _, map);
        _material ??= GlobeSurface.CreateMaterial(device, _texture);
        earth.Materials[0] = _material;
    }

    public string Readings(WeatherSummary summary)
    {
        if (picker.SelectedLocation is not { } location)
            return Legend + (map.HasNormals ? "\nClick land or ocean to track weather and monthly normals" :
                "\nClick land or ocean for cell weather. Reference normals unavailable.");

        var date = summary.Date;
        var i = map.WeatherCellIndex(location.Longitude, location.Latitude);
        var region = map.Region(map.WeatherCells[i]);
        if (map.Planetary)
        {
            var cell = map.Cell(map.WeatherCells[i]);
            var physical = cell.Physical!;
            var place = picker.SelectedProvince?.Name ?? (picker.OnLand ? "Unassigned land" : "Water");
            var text = $"{Legend}\n{date:yyyy-MM-dd}   Cell {cell.CellId}   {place}   {physical.LandFractionE6 / 10000m:F1}% land   " +
                $"Material: {physical.MaterialId}   {physical.ElevationM} m";
            if (summary.Grid is { } daily)
            {
                text += $"\nCell mean {daily.TemperatureC10[i] / 10m:F1} C   precipitation {daily.PrecipitationMm10[i] / 10m:F1} mm   soil {daily.SoilMm10[i] / 10m:F1} mm";
                if (picker.SelectedProvince is { } state && map.ProvinceRegions.ContainsKey(state.Id))
                {
                    var mean = map.ProvinceWeather(state.Id, daily.TemperatureC10, daily.PrecipitationMm10);
                    text += $"\nState mean {mean.TemperatureC10 / 10m:F1} C   precipitation {mean.PrecipitationMm10 / 10m:F1} mm";
                }
            }
            text += map.HasNormals ? $"\n{date:MMM} normal: {region.Months[date.Month - 1].TemperatureC10 / 10m:F1} C   " +
                $"{region.Months[date.Month - 1].PrecipitationMm10 / 10m:F1} mm" : "\nReference normals unavailable";
            foreach (var edge in map.Crossings)
                if (edge.A == cell.CellId || edge.B == cell.CellId)
                    text += $"\nTo {(edge.A == cell.CellId ? edge.B : edge.A)}: crest {edge.CrestM} m   ascent {edge.Ascent(physical.ElevationM)} m   block {edge.BlockPercent}%";
            return text;
        }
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
