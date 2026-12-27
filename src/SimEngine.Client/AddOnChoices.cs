using System.Text.Json;

namespace SimEngine.Client;

/// <summary>The add-ons last used with each game, remembered in <c>%AppData%/gsg/add-ons.json</c>.</summary>
public static class AddOnChoices
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(
        // Without Create the path is empty on a system that has no such folder yet.
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "gsg", "add-ons.json");

    public static IReadOnlyList<string> For(string worldId) => Load(FilePath).GetValueOrDefault(worldId) ?? [];

    public static void Remember(string worldId, IReadOnlyList<string> addOns) => Remember(FilePath, worldId, addOns);

    internal static void Remember(string path, string worldId, IReadOnlyList<string> addOns)
    {
        var choices = Load(path);
        choices[worldId] = [.. addOns];
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(choices, Indented));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not fatal: the player chooses again next time.
        }
    }

    internal static Dictionary<string, string[]> Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
