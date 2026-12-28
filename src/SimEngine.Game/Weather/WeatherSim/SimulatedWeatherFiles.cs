using WeatherSim;
using WeatherSim.Geography;

namespace SimEngine.Game.Weather;

/// <summary>Everything a pack stack says about the simulated weather of its home body, from the folder <c>climate</c>.</summary>
public sealed class SimulatedWeatherFiles
{
    private readonly Lazy<PlanetData> _planet;

    public SimulatedWeatherSettings Settings { get; }

    /// <summary>The merged <c>geography.json</c>.</summary>
    internal string Geography { get; }

    /// <summary>The weather a game begins with, whatever its date. Null until somebody has made it.</summary>
    public string? Start => _files.GetValueOrDefault(StartFile);
    private readonly IReadOnlyDictionary<string, string> _files;

    /// <summary>All files that affect the weather, in a fixed order.</summary>
    internal IReadOnlyList<string> Paths => [.. _files.Values];

    /// <param name="files">Full paths by the names in <see cref="Names"/>.</param>
    internal SimulatedWeatherFiles(SimulatedWeatherSettings settings, string geography, SortedDictionary<string, string> files)
    {
        (Settings, Geography, _files) = (settings, geography, files);
        _planet = new(ReadPlanet);
    }

    internal const string TerrainFile = "terrain.bin.gz", StartFile = "start.state";
    private const string Zones = "quake-zones.csv", Plates = "plates.csv", Volcanoes = "volcanoes.csv";

    /// <summary>Files that a higher pack replaces whole.</summary>
    internal static readonly string[] Names = [TerrainFile, Zones, Plates, Volcanoes, StartFile];

    /// <summary>The ground of the planet, for simulating it and for drawing its maps.</summary>
    /// <exception cref="InvalidDataException">One of the files has a mistake.</exception>
    public PlanetData Planet => _planet.Value;

    /// <summary>Reads a folder <c>climate</c> that is not part of an installed pack.</summary>
    public static SimulatedWeatherFiles Read(string folder, int radiusKm, int yearDays)
    {
        var files = new Packs.ClimateLayers();
        files.Merge(folder);
        return files.Build(new("planet", radiusKm, YearDays: yearDays));
    }

    /// <summary>From the body, which has other uses for it too.</summary>
    internal double RadiusKm { get; init; } = 6371;
    internal int YearDays { get; init; } = YearPart.Earth;

    public SimOptions Options(int seed, DateTime start) => Settings.Options(Planet, seed, start, RadiusKm, YearDays);

    /// <summary>Tells one ground from another. The starting weather only fits the terrain it was made on.</summary>
    public string TerrainFingerprint() => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Terrain()));

    /// <summary>Height, land and highest point of all squares, as <see cref="PlanetData"/> reads them.</summary>
    public byte[] Terrain()
    {
        using var packed = new System.IO.Compression.GZipStream(File.OpenRead(_files[TerrainFile]), System.IO.Compression.CompressionMode.Decompress);
        using var plain = new MemoryStream();
        packed.CopyTo(plain);
        return plain.ToArray();
    }

    private PlanetData ReadPlanet()
    {
        using var terrain = File.OpenRead(_files[TerrainFile]);
        using var zones = Open(Zones);
        using var plates = Open(Plates);
        using var volcanoes = Open(Volcanoes);
        try
        {
            return new PlanetData(terrain, Geography, zones, plates, volcanoes);
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{Path.GetDirectoryName(_files[TerrainFile])}: {e.Message}", e);
        }

        StreamReader? Open(string name) => _files.TryGetValue(name, out var path) ? new StreamReader(path) : null;
    }
}
