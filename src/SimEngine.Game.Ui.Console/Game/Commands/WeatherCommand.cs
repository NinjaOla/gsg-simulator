using SimEngine.Client;
using SimEngine.Game.Weather;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Game.Commands;

public sealed class WeatherCommand : ICommand
{
    public string Name => "weather";
    public string[] Aliases => [];
    public string Description => "Show station weather, a province's climate, or maps of simulated weather.";
    public string Usage => "weather [cellId] | weather province <id|name> | " + WeatherMaps.Usage;

    public bool Refreshes(string[] args) => WeatherMaps.Handles(args) && !args[0].Equals("maps", StringComparison.OrdinalIgnoreCase);

    public void Execute(GameSession session, string[] args)
    {
        if (WeatherMaps.Handles(args))
        {
            WeatherMaps.Execute(session, args);
            return;
        }
        if (session.State.Weather is not { } summary || session.World.Environment is not { } map)
        {
            AnsiConsole.WriteLine("Weather is disabled in this world.");
            return;
        }
        if (args.Length > 1 && args[0].Equals("province", StringComparison.OrdinalIgnoreCase))
        {
            var query = string.Join(' ', args[1..]);
            if (ProvinceCommand.FindProvince(session, query) is not { } found)
            {
                AnsiConsole.WriteLine($"No province found: {query}");
                return;
            }
            var (id, province) = found;
            if (!map.ProvinceRegions.TryGetValue(id.Value, out var region))
            {
                AnsiConsole.WriteLine($"Weather is disabled for {province.Name}.");
                return;
            }
            if (!map.HasNormals && summary.Grid is { } grid)
            {
                var day = map.ProvinceWeather(id.Value, grid.TemperatureC10, grid.PrecipitationMm10);
                AnsiConsole.WriteLine($"{province.Name}: {summary.Date:yyyy-MM-dd} mean {day.TemperatureC10 / 10m:F1} C, precipitation {day.PrecipitationMm10 / 10m:F1} mm.");
            }
            if (!map.HasNormals)
            {
                AnsiConsole.WriteLine("Monthly normals unavailable.");
                return;
            }
            AnsiConsole.WriteLine($"{province.Name}: {region}. Monthly normals (mean C, precipitation mm):");
            for (var month = 1; month <= 12; month++)
            {
                var normal = map.ProvinceNormal(id.Value, month);
                var name = map.YearDays == WeatherSim.YearPart.Earth ? System.Globalization.DateTimeFormatInfo.CurrentInfo.GetAbbreviatedMonthName(month) : WeatherSim.YearPart.Name(month - 1, map.YearDays);
                AnsiConsole.WriteLine($"{name}  {normal.TemperatureC10 / 10m,6:F1}  {normal.PrecipitationMm10 / 10m,7:F1}");
            }
            return;
        }
        uint cellId = 0;
        if (args.Length > 1 || (args.Length == 1 && (!uint.TryParse(args[0], out cellId) || !summary.Stations.Any(s => s.CellId == cellId))))
        {
            AnsiConsole.WriteLine($"Usage: {Usage}. Run weather to list stations.");
            return;
        }
        var time = new EarthTemperature(session.State.CurrentDate, session.State.TickDuration, map.Planet,
            summary.Grid?.Thermal?.Epoch ?? default) { YearDays = map.YearDays };
        foreach (var s in summary.Stations)
        {
            if (args.Length == 1 && cellId != s.CellId) continue;
            var station = map.Region(s.CellId);
            var sample = time.TemperatureC10(station, s.TemperatureC10, s.SoilMm10, s.RainMm10 + s.SnowfallMm10 > 0);
            AnsiConsole.WriteLine($"{summary.Date:yyyy-MM-dd} {station.Name} (cell {s.CellId}): {sample / 10m:F1} C (mean {s.TemperatureC10 / 10m:F1}), " +
                $"rain {s.RainMm10 / 10m:F1}, snow {s.SnowfallMm10 / 10m:F1}, pack {s.SnowpackMm10 / 10m:F1}, " +
                $"soil {s.SoilMm10 / 10m:F1}, runoff {s.RunoffMm10 / 10m:F1}, evaporation {s.EvaporationMm10 / 10m:F1} mm. Hazards: {s.Hazards}");
            if (args.Length == 0) continue;
            if (summary.Grid?.Thermal?.Atmosphere is { } air)
            {
                var index = map.WeatherCells.IndexOf(s.CellId);
                AnsiConsole.WriteLine($"  Wind E/N {air.EastMs10[index] / 10m:F1}/{air.NorthMs10[index] / 10m:F1} m/s, " +
                    $"pressure {air.PressureHpa10[index] / 10m:F1} hPa, uplift {air.UpliftMm10[index] / 10m:F1} mm.");
            }
            if (s.Water is { } water)
                AnsiConsole.WriteLine($"  Land storage {water.OpeningLandMm10 / 10m:F1} to {water.ClosingLandMm10 / 10m:F1} mm; " +
                    $"precipitation/evaporation: land {water.LandPrecipitationMm10 / 10m:F1}/{water.LandEvaporationMm10 / 10m:F1}, " +
                    $"sea {water.MarinePrecipitationMm10 / 10m:F1}/{water.MarineEvaporationMm10 / 10m:F1} mm.");
            if (s.Heat is { } h)
            {
                if (h.LandC10 is { } land) AnsiConsole.WriteLine($"  Land {land / 10m:F1} C");
                if (h.WaterC10 is { } sea) AnsiConsole.WriteLine($"  Mixed-layer water {sea / 10m:F1} C (currents unavailable)");
                AnsiConsole.WriteLine($"  W/m2: incident {h.IncidentWm2:F2}, absorbed {h.AbsorbedWm2:F2}, outgoing {h.OutgoingWm2:F2}, " +
                    $"surface to air {h.ExchangeWm2:F2}, external surface/air {h.SurfaceSourceWm2:F2}/{h.AirSourceWm2:F2}, " +
                    $"transport {h.TransportWm2:F2}, latent {h.LatentWm2:F2}, storage {h.StorageWm2:F2}, residual {h.ResidualJm2:G3} J/m2.");
                AnsiConsole.WriteLine($"  Albedo {h.Albedo:F3}, transmission {h.Transmission:F3}, capacity {h.CapacityJm2K:F0} J/m2/K, " +
                    $"evaporation factor {h.EvaporationFactor:F3}{(h.Saturated ? " (saturated)" : "")}.");
            }
            foreach (var source in s.Sources)
            {
                // A layer from layers.json is named after itself.
                var key = map.LabelKey(source.SourceId);
                var label = key == source.SourceId ? key : session.State.Labels.Format(key);
                if (source.Heat is { } d)
                    AnsiConsole.WriteLine($"  {label}: albedo {d.AlbedoDelta:F3}, capacity {d.CapacityDelta:P1}, sunlight {d.TransmissionDelta:P1}, " +
                        $"evaporation {d.EvaporationDelta:P1}, external surface/air {d.SurfaceWm2:F2}/{d.AirWm2:F2} W/m2.");
                AnsiConsole.WriteLine($"  {label} since {source.Effective:yyyy-MM-dd}: {source.Input} {source.Unit}, " +
                    $"{source.ShiftMC} mC, {source.ChancePointsE6 / 10000m} wet points, rain spells {source.RainSpellE6 / 10000m}%, intensity {source.IntensityE6 / 10000m}%, " +
                    $"noise {source.VariabilityE6 / 10000m}%, evaporation {source.EvaporationE6 / 10000m}%, " +
                    $"storm risk {source.StormRiskE6 / 10000m}%{(source.Saturated ? " (saturated)" : "")}");
            }
            var reference = s.ReferenceDepartureC10 is { } departure ? $"{(s.TemperatureC10 - departure) / 10m} C" : "unavailable";
            AnsiConsole.WriteLine($"  Normal {reference}, " +
                $"applied shift {s.AppliedShiftMC} mC, anomaly {s.AnomalyC10 / 10m} C -> {s.TemperatureC10 / 10m} C.");
            AnsiConsole.WriteLine($"  Wet odds {s.BaseChanceE6 / 10000m}% -> {s.WetChanceE6 / 10000m}% (draw {s.RollE6 / 10000m}%). " +
                $"Intensity x{s.IntensityE6 / 1000000m}, noise x{s.VariabilityE6 / 1000000m}, evaporation x{s.EvaporationE6 / 1000000m}.");
        }
    }
}
