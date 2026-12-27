namespace SimEngine.Game.Weather;

/// <summary>
/// Daily readings from <see cref="LiveWeather"/> in the units and grid of the regional model, so that provinces, hazards,
/// events and the interface work the same with both. It adds nothing to the weather; it only keeps count of dry and extreme days.
/// </summary>
internal sealed class SimulatedWeatherEngine(BodyMap body, DateOnly start, LiveWeather live) : IWeatherEngine
{
    /// <summary>
    /// Full ground in the regional model, mm, on which the drought limit is based. Simulated ground holds 200, or what its
    /// type sets, and is scaled to this: thin soil is dry when it is nearly empty, not always.
    /// </summary>
    private const float FullSoil = 150;

    private readonly WeatherDay[] _today = new WeatherDay[body.Cells.Length];
    private readonly WeatherObservation[] _observations = new WeatherObservation[body.Cells.Length];
    private bool _settled;

    public DateOnly NextDate { get; private set; } = start;
    public int GulfHurricaneDay => 0;
    public ReadOnlySpan<WeatherDay> Today => _today;
    public ReadOnlySpan<WeatherObservation> Observations => _observations;

    public ReadOnlySpan<WeatherDay> Step() => Step(default, [], 0);
    public ReadOnlySpan<WeatherDay> Step(Climate climate) => Step();

    /// <summary>The climate factors come from layers, which <see cref="LiveWeather"/> refuses at the start.</summary>
    public ReadOnlySpan<WeatherDay> Step(WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6)
    {
        var day = live.DayEnding(NextDate);
        var weight = live.DayHours <= 36 ? 1 : 24 / live.DayHours;
        for (var i = 0; i < _today.Length; i++)
        {
            var region = body.Regions[i];
            var (temperature, normal, rain, snow, pack, soil, soilRoom, evaporation, hurricane) = day[i];
            var prior = _today[i];
            // Where the sun stays up for days, a long night is not a cold spell: compare over a whole day of the planet.
            var anomaly = prior.AnomalyC10 + (int)MathF.Round((Tenths(temperature - normal) - prior.AnomalyC10) * weight);
            _observations[i] = new(Tenths(normal), 0, 0, 0, 0);
            if (region.Surface == ThermalSurface.Ocean)
            {
                _today[i] = new(Tenths(temperature), anomaly, Tenths(rain), Tenths(snow), 0, 0, 0, Tenths(evaporation), 0, 0, hurricane);
                continue;
            }

            var limit = region.Monsoon ? 20 : 50;
            var extreme = anomaly >= limit ? Math.Max(0, prior.ExtremeDays) + 1 :
                anomaly <= -limit ? Math.Min(0, prior.ExtremeDays) - 1 : 0;
            var scale = FullSoil / soilRoom;
            var ground = Tenths(soil * scale);
            // Only full ground lets water run off. What it was is what came in and did not stay.
            var runoff = _settled && ground >= 1350
                ? Tenths(rain + snow - evaporation) + prior.SnowpackMm10 - Tenths(pack) + (int)(prior.SoilMm10 / scale) - Tenths(soil)
                : 0;
            _today[i] = new(Tenths(temperature), anomaly, Tenths(rain), Tenths(snow), Tenths(pack), ground, Math.Max(0, runoff),
                Math.Max(0, Tenths(evaporation)), ground < 300 ? prior.DrySoilDays + 1 : 0, extreme, hurricane);
        }

        _settled = true;
        NextDate = NextDate.AddDays(1);
        return _today;
    }

    private static int Tenths(float value) => (int)MathF.Round(value * 10);

    public WeatherSnapshot Capture(BodyMap map) => new(map.Id, 0, 0, 0, 0, false, default, default, default,
        [.. map.Cells.Select((cell, i) => new CellSnapshot(cell.CellId, _today[i], _observations[i]))]);

    public void Restore(BodyMap map, WeatherSnapshot saved, DateOnly date)
    {
        if (saved.BodyId != map.Id || saved.Cells.Length != _today.Length)
            throw new InvalidDataException("The saved weather has a different grid.");
        for (var i = 0; i < _today.Length; i++)
        {
            var (id, day, observation) = saved.Cells[i];
            if (id != map.Cells[i].CellId || day.SnowpackMm10 < 0 || day.SoilMm10 is < 0 or > 1500 || day.RunoffMm10 < 0 ||
                day.RainMm10 < 0 || day.SnowfallMm10 < 0 || day.DrySoilDays < 0 || day.TemperatureC10 is < -1500 or > 1000)
                throw new InvalidDataException($"Invalid saved weather cell {id}.");
            _today[i] = day;
            _observations[i] = observation;
        }

        _settled = true;
        NextDate = date.AddDays(1);
    }
}
