using System.Globalization;
using SimEngine.Client;
using SimEngine.Game.Worlds;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Game.Commands;

public sealed class PopulationCommand : ICommand
{
    private CampaignPopulation? _population;
    public string Name => "population";
    public string[] Aliases => ["pop"];
    public string Description => "Inspect baseline and campaign population at a map location.";
    public string Usage => "population <longitude> <latitude>";
    public bool Refreshes(string[] args) => true;

    public void Execute(GameSession session, string[] args)
    {
        if (args.Length != 2 || !double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            !double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !(lon is >= -180 and <= 180 && lat is >= -90 and <= 90))
        {
            AnsiConsole.WriteLine(Usage);
            return;
        }
        if (session.State.Demographics is not { } view)
        {
            AnsiConsole.WriteLine("Campaign demographics are unavailable in this world.");
            return;
        }
        _population ??= new(WorldCatalog.Find(session.World.WorldId, session.World.AddOns)!.ReadPopulationGrid()!);
        _population.Update(view);
        AnsiConsole.WriteLine(_population.Inspect(lon, lat));
    }
}
