namespace SimEngine.Game.Population;

internal sealed record VitalRates(decimal BirthsPerThousand, int[] MortalityE6)
{
    internal const int Denominator = 12_000_000;

    internal void Validate(string country)
    {
        if (BirthsPerThousand is < 0 or > 1000 ||
            decimal.Round(BirthsPerThousand, 3) != BirthsPerThousand ||
            MortalityE6 is not { Length: DemographicLedger.AgeCount } ||
            MortalityE6.Any(r => r is < 0 or > 1_000_000))
            throw new InvalidDataException($"Invalid birth or age-specific death rates for {country}.");
    }

    internal DemographicGroup Settle(DemographicGroup opening, bool newYear, out long births, out long deaths)
    {
        var ages = opening.Ages.ToBuilder();
        var carries = opening.MortalityCarry.ToBuilder();
        deaths = 0;
        // Carries belong to the rate bucket, not to a particular person ageing out of it.
        for (var age = ages.Count - 1; age >= 0; age--)
        {
            var (lost, carry) = Monthly(ages[age], MortalityE6[age], carries[age]);
            if (lost > ages[age])
            {
                carry = checked(carry + (lost - ages[age]) * Denominator);
                lost = ages[age];
            }
            carries[age] = carry;
            deaths = checked(deaths + lost);
            ages[age] -= lost;
            if (newYear && age < ages.Count - 1)
            {
                ages[age + 1] = checked(ages[age + 1] + ages[age]);
                ages[age] = 0;
            }
        }
        var (born, birthCarry) = Monthly(opening.Total, (int)(BirthsPerThousand * 1000), opening.BirthCarry);
        births = born;
        ages[0] = checked(ages[0] + born);
        return opening with
        {
            Ages = ages.MoveToImmutable(),
            BirthCarry = birthCarry,
            MortalityCarry = carries.MoveToImmutable()
        };
    }

    private static (long Count, long Carry) Monthly(long population, int annualE6, long carry)
    {
        var numerator = (Int128)population * annualE6 + carry;
        return ((long)(numerator / Denominator), (int)(numerator % Denominator));
    }
}
