namespace SimEngine.Contracts;

public sealed record WeatherSummary(DateOnly Date, StationReading[] Stations)
{
    public int GulfHurricaneDay { get; init; }
    public WeatherGrid? Grid { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WeatherGrid? PhysicsComparison { get; init; }
}

/// <summary>Daily readings in ascending cell ID order. Geometry stays in the shared world pack.</summary>
public sealed record WeatherGrid(int[] TemperatureC10, int[] PrecipitationMm10, int[] SoilMm10);

public sealed record StationReading(uint CellId, int TemperatureC10, int AnomalyC10, int? ReferenceDepartureC10,
    int MaritimeC10, int RainMm10, int SnowfallMm10, int SnowpackMm10, int SoilMm10, int RunoffMm10,
    int EvaporationMm10, string Hazards, int BaseChanceE6, int WetChanceE6, int RollE6,
    int AppliedShiftMC, int IntensityE6, int VariabilityE6, int EvaporationE6, ClimateEffect[] Sources);

public sealed record ClimateEffect(string SourceId, DateOnly Effective, long Input, string Unit, long ShiftMC,
    long ChancePointsE6, long IntensityE6, long VariabilityE6, long EvaporationE6, long StormRiskE6, bool Saturated);
