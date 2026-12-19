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

    public string Readings(DateOnly date)
    {
        if (picker.SelectedProvince is not { } province)
            return "\nClick land for monthly normals";

        var normal = map.ProvinceNormal(province.Id, date.Month);
        return $"\n{province.Name}: {map.ProvinceRegions[province.Id]}\n" +
            $"{date:MMM} normal (1981-2010): {normal.TemperatureC10 / 10m:F1} C   {normal.PrecipitationMm10 / 10m:F1} mm";
    }

    public void Dispose() => _texture?.Dispose();
}
