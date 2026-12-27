using SimEngine.Client;
using SimEngine.Game.Worlds;
using Spectre.Console;

namespace SimEngine.Game.Ui.Console.Ui;

/// <summary>Lets the player choose the add-ons of a new game and their order.</summary>
internal static class AddOnPrompt
{
    /// <summary>Returns the game with the chosen add-ons, and remembers the choice.</summary>
    public static WorldAssetInfo Run(WorldAssetInfo game)
    {
        var id = game.WorldId;
        var chosen = WorldCatalog.UsableAddOns(id, AddOnChoices.For(id)).ToList();
        if (WorldCatalog.AddOnsFor(id, []).Count == 0)
        {
            return game;
        }

        while (true)
        {
            var addOns = WorldCatalog.AddOnsFor(id, chosen);
            var rows = chosen.Select(c => addOns.First(a => a.Id == c)).Concat(addOns.Where(a => !chosen.Contains(a.Id)))
                .Select(a => new Row(a, Describe(a))).Append(new Row(null, "[green]Done[/]")).ToArray();
            var picked = AnsiConsole.Prompt(new SelectionPrompt<Row>()
                .Title("Add-ons [dim](loaded from 1 up; if two change the same thing, the last one wins)[/]:")
                .UseConverter(r => r.Label).AddChoices(rows)).AddOn;
            if (picked is null)
            {
                break;
            }

            var next = chosen.ToList();
            var at = next.IndexOf(picked.Id);
            if (at < 0)
            {
                next.Add(picked.Id);
            }
            else
            {
                var actions = new List<string> { "Turn off" };
                if (at > 0) actions.Add("Move up");
                if (at < next.Count - 1) actions.Add("Move down");
                actions.Add("Back");
                var action = AnsiConsole.Prompt(new SelectionPrompt<string>().Title(Markup.Escape(picked.Name)).AddChoices(actions));
                if (action == "Turn off") next.RemoveAt(at);
                else if (action == "Move up") (next[at - 1], next[at]) = (next[at], next[at - 1]);
                else if (action == "Move down") (next[at + 1], next[at]) = (next[at], next[at + 1]);
            }

            try
            {
                _ = WorldCatalog.Find(id, next);
                chosen = next;
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine($"[red]Not possible:[/] {Markup.Escape(ex.Message)}");
            }
        }

        AddOnChoices.Remember(id, chosen);
        AnsiConsole.MarkupLine($"Add-ons: {(chosen.Count == 0 ? "none" : Markup.Escape(string.Join(", ", chosen)))}");
        return WorldCatalog.Find(id, chosen)!;

        string Describe(AddOnInfo addOn)
        {
            var place = chosen.IndexOf(addOn.Id);
            var mark = place < 0 ? "[[ ]]" : $"[green][[{place + 1}]][/]";
            string changes;
            try
            {
                changes = string.Join(", ", WorldCatalog.ChangesBy(id, chosen, addOn.Id));
            }
            catch (InvalidDataException ex)
            {
                changes = ex.Message;
            }
            return $"{mark} {Markup.Escape(addOn.Name)}  [dim]{Markup.Escape(changes.Length == 0 ? "no changes" : changes)}[/]";
        }
    }

    private sealed record Row(AddOnInfo? AddOn, string Label);
}
