using SimEngine.Client;
using SimEngine.Contracts;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Game.Commands;

public sealed class NewsCommand : ICommand
{
    public string Name => "news";
    public string[] Aliases => [];
    public string Description => "Show recent worldwide news.";
    public string Usage => "news [n]";

    public void Execute(GameSession session, string[] args)
    {
        var news = session.State.News;
        if (news.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]No worldwide news yet.[/]");
            return;
        }

        var count = args.Length > 0 && int.TryParse(args[0], out var n) && n > 0 ? n : 20;
        foreach (var item in news.TakeLast(count))
        {
            AnsiConsole.WriteLine(LocalizationCatalog.Current.FormatEvent(item));
        }
    }
}

public sealed class DecisionsCommand : ICommand
{
    public string Name => "decisions";
    public string[] Aliases => [];
    public string Description => "List pending decisions, deadlines and choices.";
    public string Usage => "decisions";

    public void Execute(GameSession session, string[] args)
    {
        var pending = session.State.PendingDecisions;
        if (pending.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]No pending decisions.[/]");
            return;
        }

        var countries = session.State.Countries;
        var controlled = session.State.GetControlledCountry(session.PlayerId)?.ControllableEntityId;
        foreach (var decision in pending)
        {
            var country = countries.FirstOrDefault(c => c.ControllableEntityId == decision.CountryId);
            var label = country?.Tag ?? $"Country {decision.CountryId}";
            var yours = controlled == decision.CountryId ? " (yours)" : "";
            var message = LocalizationCatalog.Current.Format(decision.Key, arguments: decision.Arguments);
            AnsiConsole.WriteLine($"#{decision.InstanceId} {label}{yours} — due {decision.Deadline:yyyy-MM-dd HH:mm}: {message}");
            foreach (var (id, key) in decision.Options)
            {
                AnsiConsole.WriteLine($"  {id}: {LocalizationCatalog.Current.Format(key, arguments: decision.Arguments)}");
            }
        }

        AnsiConsole.MarkupLine("[dim]For your country: choose <instanceId> <optionId>[/]");
    }
}

public sealed class ChooseCommand : ICommand
{
    public string Name => "choose";
    public string[] Aliases => [];
    public string Description => "Choose an option for your country's pending decision.";
    public string Usage => "choose <instanceId> <optionId>";

    public void Execute(GameSession session, string[] args)
    {
        if (args.Length != 2 || !long.TryParse(args[0], out var id))
        {
            AnsiConsole.MarkupLine($"[red]Usage:[/] {Usage}");
            return;
        }

        session.SendCommand(new ChooseEventOptionIntent(id, args[1]));
        AnsiConsole.MarkupLine("[green]Choice queued for the next tick.[/]");
    }
}
