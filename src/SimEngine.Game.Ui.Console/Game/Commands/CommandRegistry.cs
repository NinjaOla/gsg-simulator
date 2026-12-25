using SimEngine.Telemetry;

namespace SimEngine.Game.Ui.Console.Game.Commands;

public sealed class CommandRegistry
{
    private readonly Dictionary<string, ICommand> _map;

    public IReadOnlyList<ICommand> All { get; }

    public CommandRegistry(IEnumerable<ICommand> commands)
    {
        All = commands.ToList();
        _map = new Dictionary<string, ICommand>(StringComparer.OrdinalIgnoreCase);
        foreach (var cmd in All)
        {
            _map[cmd.Name] = cmd;
            foreach (var alias in cmd.Aliases)
                _map[alias] = cmd;
        }
    }

    public bool Refreshes(string input) =>
        input.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var name, .. var args] && _map.TryGetValue(name, out var cmd) && cmd.Refreshes(args);

    /// <param name="again">The screen refreshes itself; the player did nothing.</param>
    public bool TryExecute(GameSession session, string input, bool again = false)
    {
        var parts = input.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;

        if (!_map.TryGetValue(parts[0], out var cmd))
        {
            UiTelemetry.RecordAction("console", "Unknown command");
            return false;
        }

        if (!again) UiTelemetry.RecordAction("console", $"Command: {cmd.Name}");
        cmd.Execute(session, parts[1..]);
        return true;
    }
}




