using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SimEngine.Game.Weather;

public sealed record PhysicalSurface(int LandFractionE6, string MaterialId, int ElevationM = 0)
{
    [JsonIgnore]
    public ThermalSurface Surface => LandFractionE6 switch
    {
        0 => ThermalSurface.Ocean,
        < 1_000_000 => ThermalSurface.Coast,
        _ => ThermalSurface.Grassland,
    };
}

public sealed record SurfaceMaterial(string Id, string LabelKey, double Albedo, int HeatCapacityJm2K,
    double EvaporationFactor, double WindDrag, int SoilCapacityMm, double RootAccessFactor, bool Ocean = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThermalEffects? Effects { get; init; }

    public static ImmutableArray<SurfaceMaterial> EarthLike { get; } =
    [
        new("land", "material.land", 0.25, 2_500_000, 0.85, 0.5, 150, 1),
        new("ocean", "material.ocean", 0.06, 205_000_000, 1.5, 0.1, 0, 0, true),
    ];

    internal static Dictionary<string, SurfaceMaterial> Validate(ImmutableArray<SurfaceMaterial> library, string file)
    {
        if (library.IsDefaultOrEmpty) throw new InvalidDataException($"{file}: missing materials.");
        var result = new Dictionary<string, SurfaceMaterial>(StringComparer.Ordinal);
        foreach (var m in library)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Id) ||
                !m.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') || !result.TryAdd(m.Id, m))
                throw new InvalidDataException($"{file}: invalid or duplicate material id '{m?.Id}'.");
            void Require(bool condition, string field)
            {
                if (!condition) throw new InvalidDataException($"{file}: material '{m.Id}' invalid {field}.");
            }
            Require(!string.IsNullOrWhiteSpace(m.LabelKey), "labelKey");
            Require(m.Albedo is >= 0 and <= 1, "albedo");
            Require(m.HeatCapacityJm2K is >= 1000 and <= 1_000_000_000, "heatCapacityJm2K");
            Require(m.EvaporationFactor is >= 0 and <= 3, "evaporationFactor");
            Require(m.WindDrag is >= 0 and <= 1, "windDrag");
            Require(m.Ocean ? m.SoilCapacityMm == 0 : m.SoilCapacityMm is >= 1 and <= 10000, "soilCapacityMm");
            Require(m.RootAccessFactor is >= 0 and <= 1, "rootAccessFactor");
            m.Effects?.Validate($"{file}: material '{m.Id}' effects");
        }
        return result;
    }
}
