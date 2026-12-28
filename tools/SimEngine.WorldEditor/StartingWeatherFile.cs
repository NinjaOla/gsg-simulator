using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using WeatherSim.Geography;

namespace SimEngine.WorldEditor;

/// <summary>
/// The weather that games on a planet begin with. It takes minutes to make and is too large for the project file, so it lies beside it.
/// Its name holds a fingerprint of the terrain: after a change of land, heights or lakes it is not found any more, and after undo it is.
/// </summary>
public static class StartingWeatherFile
{
    private sealed record Ground(WorldProject Project, string Terrain, string Squares, string Name);
    private static Ground? _last;

    public static string PathFor(WorldProject project, string projectPath) => PathFor(GroundOf(project).Name, projectPath);

    /// <summary>The file for this terrain: beside the project, or in the installed pack that this is made from or a copy of. Null = none yet.</summary>
    public static string? Find(WorldProject project, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.Simulated) return null;
        var ground = GroundOf(project);
        if (PathFor(ground.Name, projectPath) is var path && File.Exists(path)) return path;
        foreach (var id in new[] { project.Id, project.Source }.OfType<string>())
            if (WorldCatalog.Find(id)?.SimulatedWeather is { Start: { } start } installed && installed.TerrainFingerprint() == ground.Terrain &&
                Squares(installed.Planet) == ground.Squares) return start;
        return null;
    }

    private static string PathFor(string terrain, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(projectPath);
        foreach (var ending in new[] { ".autosave", ".world.json" })
            if (projectPath.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) projectPath = projectPath[..^ending.Length];
        return $"{projectPath}.{terrain[..8]}.start.state";
    }

    private static Ground GroundOf(WorldProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        // The editor asks each time it draws its panels, and reading all of Earth's land takes a moment.
        if (_last is { Project: var last } known && last.Planet == project.Planet && ReferenceEquals(last.PhysicalLand, project.PhysicalLand) &&
            last.States == project.States && last.RadiusKm == project.RadiusKm) return known;
        var bytes = PlanetFiles.Terrain(project);
        var terrain = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var packed = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(bytes);
        packed.Position = 0;
        var squares = Squares(new PlanetData(packed, PlanetFiles.Geography(project)));
        // Ranges that raise the land themselves are part of the terrain already.
        var special = project.Planet!.Of(FeatureKind.Lake).Any() || project.Planet.Mountains.Any(m => m.CrestM == 0 || m.FootM != null);
        return _last = new(project, terrain, squares, special ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(terrain + squares))) : terrain);
    }

    /// <summary>What else decides how finely the ground is divided: the starting weather has values for each piece.</summary>
    private static string Squares(PlanetData planet) => JsonSerializer.Serialize(new
    {
        Lakes = planet.Lakes.Select(l => new { l.Surface, Shore = Points(l.Shore) }),
        Ranges = planet.Ranges.Select(m => new { m.HalfWidthKm, m.MinElevation, Spine = Points(m.Spine) }),
    });

    private static IEnumerable<float> Points((float Lat, float Lon)[] points) => points.SelectMany(p => new[] { p.Lat, p.Lon });
}
