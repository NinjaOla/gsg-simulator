namespace SimEngine.Game.Weather;

/// <summary>One body's daily weather in profile cell order. Spans are borrowed until the next step.</summary>
internal interface IWeatherEngine
{
    DateOnly NextDate { get; }
    int GulfHurricaneDay { get; }
    ReadOnlySpan<WeatherDay> Today { get; }
    ReadOnlySpan<WeatherObservation> Observations { get; }
    ReadOnlySpan<WeatherDay> Step();
    ReadOnlySpan<WeatherDay> Step(Climate climate);
    ReadOnlySpan<WeatherDay> Step(WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6);
    WeatherSnapshot Capture(BodyMap body);
    void Restore(BodyMap body, WeatherSnapshot saved, DateOnly date);
}
