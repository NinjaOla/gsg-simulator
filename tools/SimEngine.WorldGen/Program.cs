using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using SimEngine.Telemetry;

// Offline content-pipeline tool. Generates the map and countries of a pack
// (provinces.geojson, provinces.json, ownership.json and countries/) from public-domain Natural Earth
// admin-1 data. It streams the upstream file with System.Text.Json so the
// ~100 MB 10m dataset parses quickly, unlike PowerShell's ConvertFrom-Json.
//
// Usage (from repo root):
//   dotnet run --project tools/SimEngine.WorldGen -- <outputDir> [sourceFile]
//   dotnet run --project tools/SimEngine.WorldGen -- --all <outputDir> [sourceFile]
//
// Without --all it emits a curated subset of Western Europe. With --all it
// emits every country present in the source, as in the earth pack, deriving
// each country's display name from the Natural Earth `admin` property.
//
// If <sourceFile> is omitted it defaults to ne_10m_admin_1_states_provinces.geojson
// in <outputDir>, downloading it from the Natural Earth mirror when absent.

const string UpstreamUrl =
    "https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/ne_10m_admin_1_states_provinces.geojson";
const long SeedPopulation = 1_000_000;

using var telemetry = TelemetryHost.Start();
using var activitySource = new ActivitySource("SimEngine.WorldGen");
using var activity = activitySource.StartActivity("world.generate");

var positional = new List<string>();
var allCountries = false;
foreach (var arg in args)
{
    if (string.Equals(arg, "--all", StringComparison.OrdinalIgnoreCase))
    {
        allCountries = true;
    }
    else
    {
        positional.Add(arg);
    }
}

var readable = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

// Germany + immediate neighbors, keyed by Natural Earth adm0_a3, insertion-ordered.
// Used only for the curated (non --all) subset.
var curatedCountryNames = new (string Code, string Name)[]
{
    ("DEU", "Germany"),
    ("FRA", "France"),
    ("POL", "Poland"),
    ("CZE", "Czechia"),
    ("AUT", "Austria"),
    ("CHE", "Switzerland"),
    ("NLD", "Netherlands"),
    ("BEL", "Belgium"),
    ("DNK", "Denmark"),
    ("LUX", "Luxembourg"),
};
var wanted = curatedCountryNames.Select(c => c.Code).ToHashSet(StringComparer.Ordinal);

// Province properties preserved on each feature (superset of the loader's needs:
// name -> name_en -> name_alt -> adm1_code fallback chain).
string[] keep = ["name", "name_en", "name_alt", "adm1_code", "admin", "adm0_a3", "iso_3166_2"];

var outputDir = positional.Count > 0 ? positional[0] : Directory.GetCurrentDirectory();
Directory.CreateDirectory(outputDir);
var sourceFile = positional.Count > 1
    ? positional[1]
    : Path.Combine(outputDir, "ne_10m_admin_1_states_provinces.geojson");

if (!File.Exists(sourceFile))
{
    Console.WriteLine($"Downloading upstream admin-1 data to {sourceFile} ...");
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    await using var download = await http.GetStreamAsync(UpstreamUrl).ConfigureAwait(false);
    await using var fileOut = File.Create(sourceFile);
    await download.CopyToAsync(fileOut).ConfigureAwait(false);
}

Console.WriteLine($"Reading {sourceFile} ...");
var bytes = await File.ReadAllBytesAsync(sourceFile).ConfigureAwait(false);
using var doc = JsonDocument.Parse(bytes);

// Country display names, insertion-ordered. For the curated subset this is the
// hand-authored list; for --all it is discovered from the data (adm0_a3 -> admin).
var countryOrder = new List<string>();
var countryDisplayNames = new Dictionary<string, string>(StringComparer.Ordinal);
if (!allCountries)
{
    foreach (var (code, name) in curatedCountryNames)
    {
        countryOrder.Add(code);
        countryDisplayNames[code] = name;
    }
}

// Materialize matching features (cloned so we can dispose the source document).
var selected = new List<SelectedFeature>();
foreach (var feature in doc.RootElement.GetProperty("features").EnumerateArray())
{
    var props = feature.GetProperty("properties");
    if (!props.TryGetProperty("adm0_a3", out var codeEl) || codeEl.ValueKind != JsonValueKind.String)
    {
        continue;
    }

    var code = codeEl.GetString()!;
    if (!allCountries && !wanted.Contains(code))
    {
        continue;
    }

    if (allCountries && !countryDisplayNames.ContainsKey(code))
    {
        var displayName = props.TryGetProperty("admin", out var adminEl) && adminEl.ValueKind == JsonValueKind.String
            ? adminEl.GetString()!
            : code;
        countryOrder.Add(code);
        countryDisplayNames[code] = displayName;
    }

    var kept = new List<KeyValuePair<string, JsonElement>>();
    foreach (var name in keep)
    {
        if (props.TryGetProperty(name, out var value))
        {
            kept.Add(new(name, value.Clone()));
        }
    }

    var adm1 = props.TryGetProperty("adm1_code", out var adm1El) && adm1El.ValueKind == JsonValueKind.String
        ? adm1El.GetString()!
        : string.Empty;

    selected.Add(new SelectedFeature(code, adm1, kept, feature.GetProperty("geometry").Clone()));
}

// A province keeps its ID for good: packs and saves refer to it. It is the number in Natural Earth's
// adm1_code, such as 5150 in ABW-5150. These have none there, so they got one here. Never change or reuse it.
var numberless = new Dictionary<string, int>(StringComparer.Ordinal)
{
    ["AIA+99?"] = 90001,
    ["ATA+00?"] = 90002,
    ["ATA+99?"] = 90003,
    ["ATC+00?"] = 90004,
    ["AUS+00?"] = 90005,
    ["BVT+00?"] = 90006,
    ["CLP+00?"] = 90007,
    ["COL+99?"] = 90008,
    ["CSI+00?"] = 90009,
    ["CYM+00?"] = 90010,
    ["CYN+00?"] = 90011,
    ["GAZ+00?"] = 90012,
    ["GGY+00?"] = 90013,
    ["GIB+00?"] = 90014,
    ["GUM+00?"] = 90015,
    ["HMD+00?"] = 90016,
    ["IMN+00?"] = 90017,
    ["IOT+00?"] = 90018,
    ["JEY+00?"] = 90019,
    ["KAB+00?"] = 90020,
    ["KAS+00?"] = 90021,
    ["KIR+00?"] = 90022,
    ["KIR+99?"] = 90023,
    ["MAC+00?"] = 90024,
    ["MCO+00?"] = 90025,
    ["MEX+99?"] = 90026,
    ["NFK+00?"] = 90027,
    ["PCN+00?"] = 90028,
    ["PFA+00?"] = 90029,
    ["PGA+00?"] = 90030,
    ["RUS+99?"] = 90031,
    ["SAH+00?"] = 90032,
    ["SGS+00?"] = 90033,
    ["SOL+00?"] = 90034,
    ["TUV+00?"] = 90035,
    ["USG+00?"] = 90036,
    ["VAT+00?"] = 90037,
    ["VEN+99?"] = 90038,
    ["VGB+00?"] = 90039,
    ["WEB+00?"] = 90040,
};
selected.Sort((a, b) => string.CompareOrdinal(a.Adm1Code, b.Adm1Code));
foreach (var feature in selected)
{
    feature.ProvinceId = numberless.TryGetValue(feature.Adm1Code, out var own) ? own
        : int.TryParse(feature.Adm1Code.AsSpan(feature.Adm1Code.IndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number
        : throw new InvalidDataException($"{feature.Adm1Code} has no number: add an unused one to the list above.");
}
if (selected.GroupBy(f => f.ProvinceId).FirstOrDefault(g => g.Count() > 1) is { } twice)
{
    throw new InvalidDataException($"ID {twice.Key} is used by {string.Join(" and ", twice.Select(f => f.Adm1Code))}.");
}

Console.WriteLine($"Selected {selected.Count} provinces across {countryOrder.Count} countries.");
if (selected.Count == 0)
{
    Console.Error.WriteLine("No provinces matched; aborting without writing.");
    return 1;
}

var geoJsonPath = Path.Combine(outputDir, "provinces.geojson");
await using (var geoStream = File.Create(geoJsonPath))
await using (var writer = new Utf8JsonWriter(geoStream))
{
    writer.WriteStartObject();
    writer.WriteString("type", "FeatureCollection");
    writer.WriteStartArray("features");
    foreach (var feature in selected)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "Feature");

        writer.WriteStartObject("properties");
        foreach (var (name, value) in feature.Properties)
        {
            writer.WritePropertyName(name);
            value.WriteTo(writer);
        }
        writer.WriteNumber("province_id", feature.ProvinceId);
        writer.WriteEndObject();

        writer.WritePropertyName("geometry");
        feature.Geometry.WriteTo(writer);
        writer.WriteEndObject();
    }
    writer.WriteEndArray();
    writer.WriteEndObject();
}

var countriesDir = Path.Combine(outputDir, "countries");
Directory.CreateDirectory(countriesDir);
var owners = new SortedDictionary<int, string>();
foreach (var code in countryOrder)
{
    var owns = selected
        .Where(f => string.Equals(f.Adm0A3, code, StringComparison.Ordinal))
        .Select(f => f.ProvinceId)
        .ToArray();
    if (owns.Length == 0)
    {
        continue;
    }

    foreach (var id in owns)
    {
        owners.Add(id, code);
    }

    // Heuristic: no city-point join, so the capital defaults to the
    // country's first province by adm1_code. Documented in src/SimEngine.Game/data/README.md.
    await File.WriteAllTextAsync(Path.Combine(countriesDir, $"{code}.json"),
        $$"""{ "name": {{JsonSerializer.Serialize(countryDisplayNames[code], readable)}}, "capital": {{owns[0]}} }""" + "\n").ConfigureAwait(false);
}

var ownershipPath = Path.Combine(outputDir, "ownership.json");
await File.WriteAllTextAsync(ownershipPath,
    "{\n" + string.Join(",\n", owners.Select(o => $"  \"{o.Key}\": \"{o.Value}\"")) + "\n}\n").ConfigureAwait(false);

var provincesPath = Path.Combine(outputDir, "provinces.json");
await File.WriteAllTextAsync(provincesPath, "{\n" + string.Join(",\n", selected.OrderBy(f => f.ProvinceId).Select(f =>
    $"  \"{f.ProvinceId}\": {{ \"population\": {SeedPopulation} }}")) + "\n}\n").ConfigureAwait(false);

Console.WriteLine($"Wrote {geoJsonPath}, {provincesPath}, {ownershipPath} and {countriesDir}.");
return 0;

internal sealed class SelectedFeature(
    string adm0A3,
    string adm1Code,
    IReadOnlyList<KeyValuePair<string, JsonElement>> properties,
    JsonElement geometry)
{
    public string Adm0A3 { get; } = adm0A3;
    public string Adm1Code { get; } = adm1Code;
    public IReadOnlyList<KeyValuePair<string, JsonElement>> Properties { get; } = properties;
    public JsonElement Geometry { get; } = geometry;
    public int ProvinceId { get; set; }
}
