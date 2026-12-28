using System.Text.Json.Serialization;

namespace SimEngine.Contracts;

public sealed record WeatherSummary(DateOnly Date, StationReading[] Stations)
{
    public StormReading[] Storms { get; init; } = [];
    public WeatherGrid? Grid { get; init; }
}

/// <summary>A storm of a weather layer in the regional weather, on its first or a later day.</summary>
public sealed record StormReading(string Layer, int Day, int LatitudeE6, int LongitudeE6);

/// <summary>Daily readings in ascending cell ID order. Geometry stays in the shared world pack.</summary>
public sealed record WeatherGrid(int[] TemperatureC10, int[] PrecipitationMm10, int[] SoilMm10);

public sealed record StationReading(uint CellId, int TemperatureC10, int AnomalyC10, int? ReferenceDepartureC10,
    int RainMm10, int SnowfallMm10, int SnowpackMm10, int SoilMm10, int RunoffMm10,
    int EvaporationMm10, string Hazards, int BaseChanceE6, int WetChanceE6, int RollE6,
    int AppliedShiftMC, int IntensityE6, int VariabilityE6, int EvaporationE6, ClimateEffect[] Sources);

public sealed record ClimateEffect(string SourceId, DateOnly Effective, long Input, string Unit, long ShiftMC,
    long ChancePointsE6, long IntensityE6, long VariabilityE6, long EvaporationE6, long StormRiskE6, bool Saturated)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long RainSpellE6 { get; init; }
}
