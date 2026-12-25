namespace SimEngine.Game.Ui.Console.Game.Commands;

public interface ICommand
{
    string Name { get; }
    string[] Aliases { get; }
    string Description { get; }
    string Usage { get; }
    void Execute(GameSession session, string[] args);
    /// <summary>True if the output shows the game as it is now, so that the screen runs the command again as time passes.</summary>
    bool Refreshes(string[] args) => false;
}




