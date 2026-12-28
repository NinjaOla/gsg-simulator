using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SimEngine.Game.Packs;

/// <summary>Strict reading of the files in a pack.</summary>
internal static class PackFiles
{
    public static IEnumerable<string> Directories(string path) => Directory.Exists(path)
        ? Directory.EnumerateDirectories(path).Order(StringComparer.Ordinal) : [];

    public static IEnumerable<string> Json(string path) => Directory.Exists(path)
        ? Directory.EnumerateFiles(path, "*.json").Order(StringComparer.Ordinal) : [];

    /// <summary>Incremental builds can leave empty folders, also nested ones, for files that were removed.</summary>
    public static bool IsEmpty(string folder) => !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();

    public static string Identifier(string id) => !string.IsNullOrEmpty(id)
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
        ? id : throw new InvalidDataException($"Invalid content id '{id}'.");

    public static string Asset(string root, string file)
    {
        var path = RelativePath(root, file);
        return File.Exists(path) ? path : throw new InvalidDataException($"Missing asset: {path}");
    }

    public static string RelativePath(string root, string file)
    {
        if (file.Contains('\\') || file.Contains(':') || file.Split('/').Any(s => s.Trim() is "" or "." or ".."))
            throw new InvalidDataException($"{root}: invalid relative asset path '{file}'.");
        return Path.GetFullPath(file.Replace('/', Path.DirectorySeparatorChar), Path.GetFullPath(root));
    }

    public static T Read<T>(string path, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), type)
                ?? throw new InvalidDataException($"{path}: expected JSON content.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }
}
