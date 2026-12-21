using System.Text.Json.Serialization;

namespace SimEngine.Game.Weather;

// Per square metre of marine tile. Water holds the liquid-equivalent sensible
// store; the ice correction includes fusion and cooling below the interface.
[method: JsonConstructor]
public readonly record struct SeaIce(double MassKgM2, double ColdJm2)
{
    internal const double InterfaceC = -1.8;
    private const double Fusion = 334_000, IceHeat = 2100, Density = 917;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Concentration { get; init; }
    [JsonIgnore] public double Coverage => Concentration ?? (MassKgM2 > 0 ? 1 : 0);
    [JsonIgnore] public double ThicknessM => MassKgM2 / Density;
    [JsonIgnore] public double FloeThicknessM => Coverage > 0 ? ThicknessM / Coverage : 0;
    [JsonIgnore] public double EnergyJm2 => -MassKgM2 * Fusion - ColdJm2;
    [JsonIgnore] public double? TemperatureC => MassKgM2 > 0 ? InterfaceC - ColdJm2 / (MassKgM2 * IceHeat) : null;

    internal bool Valid(double water, double capacity, bool partialCover) =>
        double.IsFinite(MassKgM2) && double.IsFinite(ColdJm2) && ColdJm2 >= 0 &&
        (partialCover && MassKgM2 > 0 ? Concentration is > 0 and <= 1 && Concentration >= MassKgM2 / (capacity / 4100) : Concentration == null) &&
        (MassKgM2 == 0 ? ColdJm2 == 0 && water >= InterfaceC * capacity :
            MassKgM2 > 0 && MassKgM2 <= capacity / 4100 && TemperatureC >= -273.15 && water == InterfaceC * capacity);

    internal SeaIce WithCoverage(SeaIce prior, double openLossJm2, double waterCapacity)
    {
        if (MassKgM2 == 0) return this;
        // New ice in open water spreads at a representative 0.5 m thickness.
        // Basal growth thickens floes. During melt both area and thickness recede.
        const double newIceM = 0.5;
        double growth = MassKgM2 - prior.MassKgM2;
        double area = growth < 0 ? prior.Coverage * Math.Sqrt(MassKgM2 / prior.MassKgM2) :
            prior.Coverage + Math.Min(growth, Math.Max(0, openLossJm2) / Fusion) / (Density * newIceM);
        // Floes cannot contain more water than the local mixed-layer inventory.
        return this with { Concentration = Math.Clamp(area, MassKgM2 / (waterCapacity / 4100), 1) };
    }

    // Implicit ice/air exchange. The land response is already folded into the
    // air store and capacity. Conduction from the base freezes an equal energy
    // of liquid; it is not an external source for the column.
    internal (double Exchange, double Cold) Exchange(double netSurface, double air, double airCapacity,
        double sea, double conductance, double seconds, double waterCapacity)
    {
        double capacity = MassKgM2 * IceHeat;
        double basal = MassKgM2 < waterCapacity / 4100 ? seconds * 2.2 * Coverage / FloeThicknessM : 0;
        double coupling = conductance / (1 + conductance * sea / airCapacity);
        double offset = (netSurface - ColdJm2 + coupling * (air / airCapacity - InterfaceC)) /
            (capacity + basal + coupling);
        // At the melting point excess energy goes into fusion, not warmer ice.
        double iceC = InterfaceC + Math.Min(0, offset);
        return (coupling * (iceC - air / airCapacity), capacity * (InterfaceC - iceC));
    }

    internal static SeaIce Partition(ref double water, double capacity, double cold)
    {
        double deficit = InterfaceC * capacity - water;
        if (deficit <= 0) return default;
        water = InterfaceC * capacity;
        double available = capacity / 4100;
        double mass = (deficit - cold) / Fusion;
        if (mass >= available) return new(available, deficit - available * Fusion);
        if (mass <= 0) throw new InvalidDataException("Ice cold content exceeds the marine energy deficit.");
        return new(mass, cold);
    }
}
