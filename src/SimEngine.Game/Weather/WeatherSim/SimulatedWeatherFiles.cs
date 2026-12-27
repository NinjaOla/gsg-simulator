using WeatherSim.Geography;

namespace SimEngine.Game.Weather;

/// <summary>Everything a pack stack says about the simulated weather of its home body, from the folder <c>climate</c>.</summary>
public sealed class SimulatedWeatherFiles
{
    private readonly Lazy<PlanetData> _planet;

    public SimulatedWeatherSettings Settings { get; }

    /// <summary>The merged <c>geography.json</c>.</summary>
    internal string Geography { get; }

    /// <summary>Saved weather for the first day of a month, 1 to 12. Empty until somebody has made it.</summary>
    public IReadOnlyDictionary<int, string> Starts { get; }
    private readonly IReadOnlyDictionary<string, string> _files;

    /// <summary>All files that affect the weather, in a fixed order.</summary>
    internal IReadOnlyList<string> Paths => [.. _files.Values, .. Starts.Values];

    /// <param name="files">Full paths by the names in <see cref="Names"/>.</param>
    internal SimulatedWeatherFiles(SimulatedWeatherSettings settings, string geography, SortedDictionary<string, string> files,
        SortedDictionary<int, string> starts)
    {
        (Settings, Geography, _files, Starts) = (settings, geography, files, starts);
        _planet = new(Read);
    }

    internal const string TerrainFile = "terrain.bin.gz";
    private const string Zones = "quake-zones.csv", Plates = "plates.csv", Volcanoes = "volcanoes.csv";

    /// <summary>Files that a higher pack replaces whole.</summary>
    internal static readonly string[] Names = [TerrainFile, Zones, Plates, Volcanoes];

    /// <summary>The ground of the planet, for simulating it and for drawing its maps.</summary>
    /// <exception cref="InvalidDataException">One of the files has a mistake.</exception>
    public PlanetData Planet => _planet.Value;

    private PlanetData Read()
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

    /// <summary>The month whose first day is closest to the date.</summary>
    internal static int NearestStart(DateOnly date, IEnumerable<int> months)
    {
        var now = date.Month - 1 + (date.Day > 15 ? 1 : 0);
        return months.MinBy(m => Math.Abs((now - (m - 1) + 18) % 12 - 6));
    }
}
