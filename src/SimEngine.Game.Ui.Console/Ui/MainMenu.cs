using SimEngine.Client;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Ui;

public enum MainMenuChoice { SinglePlayer, HostMultiplayer, JoinMultiplayer, LoadGame, Quit }

public static class MainMenu
{
    public static MainMenuChoice Show()
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(
            new FigletText("GSG Engine")
                .Centered()
                .Color(Color.Gold1));

        static string Label(string key) => Markup.Escape(LocalizationCatalog.Current.Format($"ui.menu.{key}"));
        AnsiConsole.Write(new Rule($"[dim]{Label("subtitle")}[/]").RuleStyle("dim grey"));
        AnsiConsole.WriteLine();

        return AnsiConsole.Prompt(
            new SelectionPrompt<MainMenuChoice>()
                .Title(Label("prompt"))
                .UseConverter(c => c switch
                {
                    MainMenuChoice.SinglePlayer => Label("single"),
                    MainMenuChoice.HostMultiplayer => Label("host"),
                    MainMenuChoice.JoinMultiplayer => Label("join"),
                    MainMenuChoice.LoadGame => Label("load"),
                    MainMenuChoice.Quit => Label("quit"),
                    _ => c.ToString(),
                })
                .AddChoices(Enum.GetValues<MainMenuChoice>()));
    }

    /// <summary>Shows a markup message and waits for a key before returning to the menu.</summary>
    public static void ShowNotice(string markup)
    {
        AnsiConsole.MarkupLine(markup);
        AnsiConsole.MarkupLine("[dim]Press any key.[/]");
        System.Console.ReadKey(intercept: true);
    }
}




