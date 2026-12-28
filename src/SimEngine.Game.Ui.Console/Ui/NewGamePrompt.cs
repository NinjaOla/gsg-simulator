using System.Globalization;
using SimEngine.Game.Worlds;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Ui;

/// <summary>New-game choices shared by single-player and hosting.</summary>
internal sealed record NewGameOptions(WorldAssetInfo World, DateTimeOffset StartDate, ulong Seed, bool SimulatedWeather);

/// <summary>Prompts for world, add-ons, weather model, start date, and seed.</summary>
internal static class NewGamePrompt
{
    public static NewGameOptions Run()
    {
        foreach (var problem in WorldCatalog.Problems)
        {
            AnsiConsole.MarkupLine($"[yellow]Left out:[/] {Markup.Escape(problem)}");
        }

        var world = AnsiConsole.Prompt(
            new SelectionPrompt<WorldAssetInfo>()
                .Title("Select a world:")
                .UseConverter(w => w.DisplayName)
                .AddChoices(WorldCatalog.All));
        world = AddOnPrompt.Run(world);

        var simulatedWeather = world.OnlySimulatedWeather || world.SupportsSimulatedWeather && AnsiConsole.Prompt(
            new SelectionPrompt<bool>()
                .Title("Weather:")
                .UseConverter(p => p
                    ? "Simulated: air and sea calculated every hour, with weather maps (needs a fast processor)"
                    : "Regional: daily weather from each region's climate (light)")
                .AddChoices(false, true));
        if (world.SupportsSimulatedWeather)
        {
            AnsiConsole.MarkupLine($"Weather: {(simulatedWeather ? "simulated" : "regional")}");
        }

        var startDateStr = AnsiConsole.Prompt(
            new TextPrompt<string>("Start date [dim](yyyy-MM-dd)[/]:")
                .DefaultValue(world.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Validate(s =>
                    DateTimeOffset.TryParseExact(s, "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                        ? ValidationResult.Success()
                        : ValidationResult.Error("[red]Enter a date in yyyy-MM-dd format[/]")));

        var startDate = DateTimeOffset.ParseExact(startDateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        var seedStr = AnsiConsole.Prompt(
            new TextPrompt<string>("PRNG seed [dim](0 = random)[/]:")
                .DefaultValue("0")
                .Validate(s =>
                    ulong.TryParse(s, CultureInfo.InvariantCulture, out _)
                        ? ValidationResult.Success()
                        : ValidationResult.Error("[red]Enter a non-negative integer[/]")));

        ulong seed = ulong.Parse(seedStr, CultureInfo.InvariantCulture);
        if (seed == 0)
            seed = (ulong)Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        AnsiConsole.MarkupLine($"[dim]Seed: {seed}[/]");
        AnsiConsole.WriteLine();
        return new NewGameOptions(world, startDate, seed, simulatedWeather);
    }
}
