namespace SimEngine.Game.Weather;

/// <summary>
/// Signed contributions. Wet chance is in points; other E6 channels are relative. Rain spells also change the wet chance,
/// but never of a season that is always dry or always wet, so equal pushes both ways keep the average.
/// </summary>
public readonly record struct Climate(long MeanTemperatureMC = 0, long WetChanceE6 = 0,
    long WetIntensityE6 = 0, long VariabilityE6 = 0, long EvaporationE6 = 0, long StormRiskE6 = 0,
    long RainSpellE6 = 0, long StormRainMm10 = 0)
{
    internal const int One = 1_000_000;

    public static Climate operator +(Climate a, Climate b) => checked(new(
        a.MeanTemperatureMC + b.MeanTemperatureMC, a.WetChanceE6 + b.WetChanceE6,
        a.WetIntensityE6 + b.WetIntensityE6, a.VariabilityE6 + b.VariabilityE6,
        a.EvaporationE6 + b.EvaporationE6, a.StormRiskE6 + b.StormRiskE6,
        a.RainSpellE6 + b.RainSpellE6, a.StormRainMm10 + b.StormRainMm10));

    internal Climate Scale(long amount, long capacity)
    {
        long Apply(long value) => Round((Int128)value * amount, capacity);
        return new(Apply(MeanTemperatureMC), Apply(WetChanceE6), Apply(WetIntensityE6),
            Apply(VariabilityE6), Apply(EvaporationE6), Apply(StormRiskE6),
            Apply(RainSpellE6), Apply(StormRainMm10));
    }

    internal static long Round(Int128 numerator, long denominator)
    {
        var (whole, rest) = Int128.DivRem(numerator, denominator);
        var twice = Int128.Abs(rest) * 2;
        if (twice > denominator || (twice == denominator && (whole & 1) != 0))
            whole += Int128.Sign(rest);
        return checked((long)whole);
    }

    internal WeatherFactors Resolve() => new(
        (int)Math.Clamp(MeanTemperatureMC, -30_000, 30_000),
        (int)Math.Clamp(WetChanceE6, -One, One),
        One + (int)Math.Clamp(WetIntensityE6, -One, 3 * One),
        One + (int)Math.Clamp(VariabilityE6, -One, 2 * One),
        One + (int)Math.Clamp(EvaporationE6, -One, 2 * One),
        (int)Math.Clamp(RainSpellE6, -One, One),
        (int)Math.Clamp(StormRainMm10, 0, 10_000));
}

public readonly record struct WeatherFactors(int ShiftMC, int ChancePointsE6, int IntensityE6,
    int VariabilityE6, int EvaporationE6, int RainSpellE6 = 0, int StormRainMm10 = 0)
{
    internal static int Round(long value, int divisor)
    {
        var whole = Math.DivRem(value, divisor, out var remainder);
        var twice = Math.Abs(remainder) * 2;
        if (twice > divisor || (twice == divisor && (whole & 1) != 0))
            whole += Math.Sign(remainder);
        return checked((int)whole);
    }

    internal static int Adjust(int value, int factor) =>
        factor == Climate.One ? value : Round((long)value * factor, Climate.One);
}

[method: System.Text.Json.Serialization.JsonConstructor]
public readonly record struct WeatherObservation(int? NormalC10, int BaseChanceE6,
    int WetChanceE6, int RollE6);
