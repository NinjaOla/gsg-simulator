#:project ../src/SimEngine.Game/SimEngine.Game.csproj

using System.Diagnostics;
using SimEngine.Game.Weather;

var seed = args.Length == 0 ? 42UL : ulong.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
var profiles = EarthExamples.Regions;
var start = new DateOnly(2024, 1, 1);
var weather = new EarthWeather(profiles, start, seed);
Console.WriteLine("Date       Region          C   Rain   Snow   Soil Runoff (mm, snow as water)   Events");
while (weather.NextDate.Year == start.Year)
{
    var date = weather.NextDate;
    var today = weather.Step();
    if (weather.GulfHurricaneDay > 0)
    {
        Console.WriteLine($"{date:yyyy-MM-dd} Gulf of Mexico: hurricane day {weather.GulfHurricaneDay}");
    }

    for (var i = 0; i < profiles.Length; i++)
    {
        var day = today[i];
        var events = (day.HurricaneExposure ? " coastal warning" : "") + (day.Drought ? " drought" : "") +
            (day.Snowstorm ? " snowstorm" : "") + (day.FloodRisk ? " flood risk" : "") +
            (day.Heatwave ? " heatwave" : "") + (day.ColdSnap ? " cold snap" : "");
        if (date.Day == 1 || events.Length > 0)
        {
            Console.WriteLine($"{date:yyyy-MM-dd} {profiles[i].Name,-12} {day.TemperatureC10 / 10m,5:F1} " +
                $"{day.RainMm10 / 10m,6:F1} {day.SnowfallMm10 / 10m,6:F1} {day.SoilMm10 / 10m,6:F1} " +
                $"{day.RunoffMm10 / 10m,6:F1} {events}");
        }
    }
}

// Repeated profiles measure update cost, not geographical coverage.
const int cells = 12_750;
var load = new EarthWeather([.. Enumerable.Range(0, cells).Select(i => profiles[i % profiles.Length])], start, seed);
for (var i = 0; i < 30; i++)
{
    load.Step();
}

var before = GC.GetAllocatedBytesForCurrentThread();
var timestamp = Stopwatch.GetTimestamp();
for (var i = 0; i < 365; i++)
{
    load.Step();
}

var elapsed = Stopwatch.GetElapsedTime(timestamp);
var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
Console.WriteLine($"{cells} cells x 365 days: {elapsed.TotalMilliseconds:F1} ms, {allocated} managed bytes");
