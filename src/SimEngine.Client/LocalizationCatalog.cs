using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SimEngine.Contracts;

namespace SimEngine.Client;

[JsonSourceGenerationOptions(AllowDuplicateProperties = false)]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "Strings")]
internal sealed partial class LocalizationJson : JsonSerializerContext;

public sealed partial class LocalizationCatalog
{
    private readonly Dictionary<string, string> _templates = new(StringComparer.Ordinal);
    private readonly CultureInfo _culture;
    private static readonly Lazy<LocalizationCatalog> DefaultCatalog = new(() =>
        Load(Environment.GetEnvironmentVariable("GSG_LANGUAGE") ?? CultureInfo.CurrentUICulture.Name));

    public static LocalizationCatalog Current => DefaultCatalog.Value;

    private LocalizationCatalog(CultureInfo culture) => _culture = culture;

    public static LocalizationCatalog Load(string language, string? root = null) => Load(language, root, []);

    public static LocalizationCatalog Load(string language, string? root, IReadOnlyList<string> overlays)
    {
        root ??= Path.Combine(AppContext.BaseDirectory, "localization");
        var culture = CultureInfo.GetCultureInfo(string.IsNullOrEmpty(language) ? "en" : language);
        var catalog = new LocalizationCatalog(culture);
        var languages = new Stack<string>();
        for (var current = culture; current.Name.Length != 0 && current.Name != "en"; current = current.Parent)
        {
            languages.Push(current.Name);
        }

        languages.Push("en");
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in languages)
        foreach (var source in new[] { root }.Concat(overlays))
        {
            var directory = Path.Combine(source, name);
            if ((name != "en" || source != root) && !Directory.Exists(directory))
            {
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal))
            {
                try
                {
                    var labels = JsonSerializer.Deserialize(File.ReadAllBytes(file), LocalizationJson.Default.Strings)
                        ?? throw new InvalidDataException($"Expected a localization object in '{file}'.");
                    foreach (var (key, value) in labels)
                    {
                        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value) || !seen.Add(key))
                        {
                            throw new InvalidDataException($"Blank or duplicate localization entry '{key}' in '{file}'.");
                        }

                        entries[key] = value;
                    }
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException($"Invalid localization file '{file}': {ex.Message}", ex);
                }
            }
        }

        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in entries.Keys)
        {
            Expand(key);
        }

        return catalog;

        string Expand(string key)
        {
            if (catalog._templates.TryGetValue(key, out var cached))
            {
                return cached;
            }

            if (!entries.TryGetValue(key, out var template))
            {
                throw new InvalidDataException($"Missing localization reference '{key}'.");
            }

            if (!active.Add(key) || active.Count > 64)
            {
                throw new InvalidDataException($"Circular or excessive localization nesting at '{key}'.");
            }

            var length = template.Length;
            var expanded = Token().Replace(template, match =>
            {
                var token = match.Groups[1].Value;
                if (token.Length == 0)
                {
                    throw new InvalidDataException($"Invalid placeholder in '{key}'.");
                }

                if (token[0] != '@')
                {
                    return match.Value;
                }

                var value = Expand(token[1..]);
                length += value.Length - match.Length;
                if (length > 65536)
                {
                    throw new InvalidDataException($"Localization expansion too large in '{key}'.");
                }

                return value;
            });
            active.Remove(key);
            return catalog._templates[key] = expanded;
        }
    }

    [GeneratedRegex(@"\{([^{}]+)\}|[{}]")]
    private static partial Regex Token();

    public string Country(string tag, string fallback) => _templates.GetValueOrDefault($"country.{tag}", fallback);

    public string Funds(long fundsE2) => (fundsE2 / 100m).ToString("N2", _culture);

    public string Format(string key, IReadOnlyDictionary<string, object>? values = null,
        LocalizationArguments? arguments = null)
    {
        if (!_templates.TryGetValue(key, out var template))
        {
            return $"[{key}]";
        }

        return Token().Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            if (values != null && values.TryGetValue(name, out var value))
            {
                return Convert.ToString(value, _culture) ?? match.Value;
            }

            return (name, arguments) switch
            {
                ("country.tag", { } args) => args.Tag,
                ("country" or "country.short", { } args) => Country(args.Tag, args.Country),
                (_, { } args) when name.StartsWith("country.", StringComparison.Ordinal) && name.Length > "country.".Length =>
                    _templates.TryGetValue($"country.{args.Tag}.{name["country.".Length..]}", out var form)
                        ? form : Country(args.Tag, args.Country),
                ("economy.funds", { } args) => Funds(args.FundsE2),
                ("population.total", { } args) => args.Population.ToString("N0", _culture),
                _ => match.Value
            };
        });
    }

    public string FormatEvent(WorldNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        return $"{news.Date:yyyy-MM-dd HH:mm} {Format("common.news")}: {Format(news.Key, arguments: news.Arguments)}";
    }
}
