using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Seeding;

/// <summary>Starting values for new games, never reapplied when loading a save.</summary>
public sealed record GameSetup
{
    public required DateOnly StartDate { get; init; }
    public required int AnnualGrowthRateE6 { get; init; }
    public required int MonthlyProductionE2 { get; init; }
    public required long InitialTreasuryE2 { get; init; }
    public required StandaloneSetup Standalone { get; init; }

    public static GameSetup Load() => Load(WorldCatalog.SetupPath);

    internal static GameSetup Load(string path)
    {
        using var stream = File.OpenRead(path);
        try
        {
            var setup = JsonSerializer.Deserialize(stream, SetupJsonContext.Default.GameSetup)
                ?? throw new InvalidDataException($"Game setup '{path}' was empty.");
            if (setup.MonthlyProductionE2 < 0 || setup.AnnualGrowthRateE6 < -1_000_000)
            {
                throw new InvalidDataException($"Game setup '{path}' requires nonnegative production and annual growth of at least -100%.");
            }

            if (setup.Standalone is not { ProvincePopulation: >= 0 } standalone
                || string.IsNullOrWhiteSpace(standalone.CountryTag) || string.IsNullOrWhiteSpace(standalone.CountryName))
            {
                throw new InvalidDataException($"Game setup '{path}' requires a standalone country tag, name and nonnegative province population.");
            }

            return setup;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid game setup '{path}': {ex.Message}", ex);
        }
    }
}

/// <summary>Only for states created without authored province and country data.</summary>
public sealed record StandaloneSetup(long ProvincePopulation, string CountryTag, string CountryName);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(GameSetup))]
internal sealed partial class SetupJsonContext : JsonSerializerContext;
