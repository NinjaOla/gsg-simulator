using System.Security.Cryptography;
using SimEngine.Game.Worlds;

namespace SimEngine.WorldEditor;

/// <summary>
/// The weather that games on a planet begin with. It takes minutes to make and is too large for the project file, so it lies beside it.
/// Its name holds a fingerprint of the terrain: after a change of land or heights it is not found any more, and after undo it is.
/// </summary>
public static class StartingWeatherFile
{
    public static string PathFor(WorldProject project, string projectPath) => PathFor(Fingerprint(project), projectPath);

    /// <summary>The file for this terrain: beside the project, or in the installed pack that was made from it. Null = none yet.</summary>
    public static string? Find(WorldProject project, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.Planetary) return null;
        var terrain = Fingerprint(project);
        if (PathFor(terrain, projectPath) is var path && File.Exists(path)) return path;
        return WorldCatalog.Find(project.Id)?.SimulatedWeather is { Start: { } start } installed && installed.TerrainFingerprint() == terrain ? start : null;
    }

    private static string PathFor(string terrain, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(projectPath);
        foreach (var ending in new[] { ".autosave", ".world.json" })
            if (projectPath.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) projectPath = projectPath[..^ending.Length];
        return $"{projectPath}.{terrain[..8]}.start.state";
    }

    private static string Fingerprint(WorldProject project) => Convert.ToHexStringLower(SHA256.HashData(PlanetFiles.Terrain(project)));
}
