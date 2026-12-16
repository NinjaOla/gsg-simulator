using SimEngine.Contracts;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Game.Commands;

public sealed class StepCommand : ICommand
{
    public string Name => "step";
    public string[] Aliases => ["s"];
    public string Description => "Debug: advance ticks immediately (game must be paused).";
    public string Usage => "step [n|hour|day|week|month|year]";

    public void Execute(GameSession session, string[] args)
    {
        int ticks = ParseTicks(args, session.State.TickDuration);
        if (ticks <= 0)
        {
            AnsiConsole.MarkupLine($"[red]Invalid step for this clock.[/] Usage: {Markup.Escape(Usage)}");
            return;
        }

        if (session.State.Stage != SessionStage.Paused)
        {
            AnsiConsole.MarkupLine("[yellow]Pause the game first[/] [dim](Space)[/] to use [yellow]step[/].");
            return;
        }

        var before = session.State.CurrentDate;
        var executed = session.Advance(ticks).TicksExecuted;
        var after = session.State.CurrentDate;
        AnsiConsole.MarkupLine(
            $"[green]{before:yyyy-MM-dd HH:mm}[/] [dim]->[/] [bold gold1]{after:yyyy-MM-dd HH:mm}[/]  " +
            $"[dim](+{executed} tick{(executed == 1 ? "" : "s")})[/]");
    }

    private static int ParseTicks(string[] args, TimeSpan tickDuration)
    {
        if (args.Length == 0)
        {
            return 1;
        }

        if (int.TryParse(args[0], out var ticks))
        {
            return ticks;
        }

        var duration = args[0].ToLowerInvariant() switch
        {
            "hour" => TimeSpan.FromHours(1),
            "day" => TimeSpan.FromDays(1),
            "week" => TimeSpan.FromDays(7),
            "month" => TimeSpan.FromDays(30),
            "year" => TimeSpan.FromDays(365),
            _ => TimeSpan.Zero,
        };

        return duration.Ticks % tickDuration.Ticks == 0 ? checked((int)(duration.Ticks / tickDuration.Ticks)) : -1;
    }
}




