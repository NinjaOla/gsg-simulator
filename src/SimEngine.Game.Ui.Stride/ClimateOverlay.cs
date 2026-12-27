using SimEngine.Contracts;
using SimEngine.Game.Weather;
using Stride.Engine;
using Stride.Graphics;
using Stride.Rendering;
using WeatherSim;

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
        var part = YearPart.Of(date, map.YearDays).Index;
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
                if (daily.Thermal is { } thermal)
                {
                    text += $"   surface {thermal.SurfaceC10[i] / 10m:F1} C";
                    if (physical.LandFractionE6 < 1_000_000) text += "\nThermal ocean - currents unavailable";
                    if (thermal.Atmosphere is { } air)
                    {
                        text += $"\nWind E/N {air.EastMs10[i] / 10m:F1}/{air.NorthMs10[i] / 10m:F1} m/s   pressure {air.PressureHpa10[i] / 10m:F1} hPa" +
                            $"   snowpack {air.SnowpackMm10[i] / 10m:F1} mm   uplift {air.UpliftMm10[i] / 10m:F1} mm";
                    }
                    if (summary.Stations.FirstOrDefault(s => s.CellId == cell.CellId) is { Heat: { } h } station)
                    {
                        if (h.LandC10 != null && h.WaterC10 != null)
                            text += $"\nLand {h.LandC10 / 10m:F1} C   water {h.WaterC10 / 10m:F1} C";
                        if (station.Water is { } water)
                            text += $"\nLand P/E {water.LandPrecipitationMm10 / 10m:F1}/{water.LandEvaporationMm10 / 10m:F1}   runoff {station.RunoffMm10 / 10m:F1}" +
                                $"   sea P/E {water.MarinePrecipitationMm10 / 10m:F1}/{water.MarineEvaporationMm10 / 10m:F1} mm";
                        text += $"\nW/m2: sun {h.IncidentWm2:F1}   absorbed {h.AbsorbedWm2:F1}   outgoing {h.OutgoingWm2:F1}   to air {h.ExchangeWm2:F1}" +
                            $"\nExternal ground/air {h.SurfaceSourceWm2:F1}/{h.AirSourceWm2:F1}   transport {h.TransportWm2:F1}   latent {h.LatentWm2:F1}   stored {h.StorageWm2:F1} W/m2" +
                            $"\nAlbedo {h.Albedo:F2}   transmission {h.Transmission:F2}   capacity {h.CapacityJm2K / 1e6:F2} MJ/m2/K" +
                            (h.Saturated ? "   saturated" : "");
                        foreach (var source in station.Sources)
                            if (source.Heat is { } d)
                                text += $"\n{source.SourceId}: albedo {d.AlbedoDelta:+0.00;-0.00;0}   surface/air {d.SurfaceWm2:F1}/{d.AirWm2:F1} W/m2";
                    }
                }
                if (picker.SelectedProvince is { } state && map.ProvinceRegions.ContainsKey(state.Id))
                {
                    var mean = map.ProvinceWeather(state.Id, daily.TemperatureC10, daily.PrecipitationMm10);
                    text += $"\nState mean {mean.TemperatureC10 / 10m:F1} C   precipitation {mean.PrecipitationMm10 / 10m:F1} mm";
                }
            }
            text += map.HasNormals ? $"\n{YearPart.Name(part, map.YearDays)} normal: {region.Months[part].TemperatureC10 / 10m:F1} C   " +
                $"{region.Months[part].PrecipitationMm10 / 10m:F1} mm" : "\nReference normals unavailable";
            for (int j = 0; j < map.Crossings.Length; j++)
            {
                var edge = map.Crossings[j];
                if (edge.A != cell.CellId && edge.B != cell.CellId) continue;
                text += summary.Grid?.Thermal?.Atmosphere is { } flow
                    ? WindOverlay.Crossing(edge, flow.CrossingPermille[j], flow.CrossingUpliftMm10[j])
                    : $"\nTo {(edge.A == cell.CellId ? edge.B : edge.A)}: block {edge.BlockPercent}%";
                text += $"   crest {edge.CrestM} m   ascent {edge.Ascent(physical.ElevationM)} m";
            }
            return text;
        }
        var label = picker.OnLand ? region.Name : map.Cell(map.WeatherCells[i]).ClimateAt(false, region.Months.AsSpan());
        var normal = region.Months[part];
        if (picker.SelectedProvince is { } province && map.ProvinceRegions.ContainsKey(province.Id))
        {
            label = $"{province.Name}: {map.ProvinceRegions[province.Id]}";
            normal = map.ProvinceNormal(province.Id, part + 1);
        }
        var local = "";
        if (summary.Grid is { } grid)
        {
            local = $"\nCell {map.WeatherCells[i]} daily mean {grid.TemperatureC10[i] / 10m:F1} C   precipitation {grid.PrecipitationMm10[i] / 10m:F1} mm";
        }
        var period = map.NormalsPeriod is { } years ? $" ({years})" : "";
        return $"\n{label}\n" +
            $"{date:MMM} normal{period}: {normal.TemperatureC10 / 10m:F1} C   {normal.PrecipitationMm10 / 10m:F1} mm" + local;
    }

    public void Dispose() => _texture?.Dispose();
}
