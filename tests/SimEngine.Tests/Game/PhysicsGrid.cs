using SimEngine.Game.Weather;

namespace SimEngine.Tests.Game;

/// <summary>A planet for the tests of the older physical weather model: Divide as it was before it got simulated weather.</summary>
internal static class PhysicsGrid
{
    public static string Path { get; } = System.IO.Path.Combine(AppContext.BaseDirectory, "Physics", "divide.json");
    public static EnvironmentProfile Read() => EnvironmentProfile.Read(Path);
}
