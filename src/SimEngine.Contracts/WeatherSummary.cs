using System.Text.Json.Serialization;

namespace SimEngine.Contracts;

public sealed record WeatherSummary(DateOnly Date, StationReading[] Stations)
{
    public StormReading[] Storms { get; init; } = [];
    public WeatherGrid? Grid { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WeatherGrid? PhysicsComparison { get; init; }
}

/// <summary>A storm of a weather layer in the regional weather, on its first or a later day.</summary>
public sealed record StormReading(string Layer, int Day, int LatitudeE6, int LongitudeE6);

/// <summary>Daily readings in ascending cell ID order. Geometry stays in the shared world pack.</summary>
public sealed record WeatherGrid(int[] TemperatureC10, int[] PrecipitationMm10, int[] SoilMm10)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThermalGrid? Thermal { get; init; }
}

public sealed record ThermalGrid(DateOnly Epoch, int[] SurfaceC10)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AtmosphereGrid? Atmosphere { get; init; }
}

/// <summary>Settled fields in grid order. Signed crossing transport follows the shared profile's A-to-B order.</summary>
public sealed record AtmosphereGrid(int[] EastMs10, int[] NorthMs10, int[] PressureHpa10, int[] SnowpackMm10,
    int[] UpliftMm10, int[] CrossingPermille, int[] CrossingUpliftMm10);

public sealed record WaterReading(long OpeningLandMm10, int LandPrecipitationMm10, int LandEvaporationMm10,
    long ClosingLandMm10, int MarinePrecipitationMm10, int MarineEvaporationMm10);

public sealed record HeatReading(int? LandC10, int? WaterC10, double IncidentWm2, double AbsorbedWm2, double OutgoingWm2,
    double ExchangeWm2, double SurfaceSourceWm2, double AirSourceWm2, double LatentWm2, double StorageWm2,
    double ResidualJm2, double Albedo, double Transmission, double CapacityJm2K, double EvaporationFactor, bool Saturated)
{
    public double TransportWm2 { get; init; }
}

public sealed record StationReading(uint CellId, int TemperatureC10, int AnomalyC10, int? ReferenceDepartureC10,
    int RainMm10, int SnowfallMm10, int SnowpackMm10, int SoilMm10, int RunoffMm10,
    int EvaporationMm10, string Hazards, int BaseChanceE6, int WetChanceE6, int RollE6,
    int AppliedShiftMC, int IntensityE6, int VariabilityE6, int EvaporationE6, ClimateEffect[] Sources)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HeatReading? Heat { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WaterReading? Water { get; init; }
}

public sealed record ClimateEffect(string SourceId, DateOnly Effective, long Input, string Unit, long ShiftMC,
    long ChancePointsE6, long IntensityE6, long VariabilityE6, long EvaporationE6, long StormRiskE6, bool Saturated)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long RainSpellE6 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HeatEffect? Heat { get; init; }
}

public sealed record HeatEffect(double AlbedoDelta, double CapacityDelta, double TransmissionDelta,
    double SurfaceWm2, double AirWm2, double EvaporationDelta);
