using System.Text.Json;

// Run from the repository root. The census grid, not these national weights, supplies resident totals.
const string api = "https://ec.europa.eu/eurostat/api/dissemination/statistics/1.0/data/";
const string query = "?lang=en&time=2021&geo=NO&geo=SE&geo=FI";
using var client = new HttpClient();
using var dataset = JsonDocument.Parse(await client.GetByteArrayAsync(api + "demo_pjan" + query + "&sex=T"));
using var births = JsonDocument.Parse(await client.GetByteArrayAsync(api + "demo_gind" + query + "&indic_de=GBIRTHRT"));
using var deaths = JsonDocument.Parse(await client.GetByteArrayAsync(api + "demo_mlifetable" + query + "&sex=T&indic_de=DEATHRATE"));
var root = dataset.RootElement;
var dimensions = root.GetProperty("dimension");
var ages = Index("age");
var countries = Index("geo");
if (!root.GetProperty("id").EnumerateArray().Select(x => x.GetString()).SequenceEqual(["freq", "unit", "age", "sex", "geo", "time"]) ||
    !root.GetProperty("size").EnumerateArray().Select(x => x.GetInt32()).SequenceEqual([1, 1, 103, 1, 3, 1]) ||
    Index("time").GetProperty("2021").GetInt32() != 0 || Index("unit").GetProperty("NR").GetInt32() != 0 ||
    Index("sex").GetProperty("T").GetInt32() != 0)
    throw new InvalidDataException("Unexpected Eurostat dimensions.");

var profiles = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
var rates = new SortedDictionary<string, (decimal Births, int[] Deaths)>(StringComparer.Ordinal);
foreach (var (code, tag) in new[] { ("NO", "NOR"), ("SE", "SWE"), ("FI", "FIN") })
{
    var country = countries.GetProperty(code).GetInt32();
    long Count(string age) => root.GetProperty("value")
        .GetProperty((ages.GetProperty(age).GetInt32() * 3 + country).ToString(System.Globalization.CultureInfo.InvariantCulture))
        .GetInt64();
    var weights = Enumerable.Range(0, 101).Select(age =>
        Count(age switch { 0 => "Y_LT1", 100 => "Y_OPEN", _ => $"Y{age}" })).ToArray();
    if (weights.Any(n => n < 0) || Count("UNK") != 0 || weights.Sum() != Count("TOTAL"))
        throw new InvalidDataException($"Incomplete national age counts for {tag}.");
    profiles.Add(tag, weights);
    var birthRate = Rate(births.RootElement, "GBIRTHRT", code);
    var mortality = Enumerable.Range(0, 101).Select(age =>
    {
        var key = age switch { 0 => "Y_LT1", >= 95 => "Y_GE95", _ => $"Y{age}" };
        var rate = Rate(deaths.RootElement, "DEATHRATE", code, key) * 1_000_000;
        if (rate != decimal.Truncate(rate) || rate is < 0 or > 1_000_000)
            throw new InvalidDataException($"Invalid mortality rate for {tag}, age {age}.");
        return (int)rate;
    }).ToArray();
    rates.Add(tag, (birthRate, mortality));
    Console.WriteLine($"{tag}: {weights.Sum()} residents, {birthRate} annual births per 1,000");
}

const string path = "src/SimEngine.Game/data/packs/earth-demo/bodies/earth/population/age-profiles.json";
using var file = File.Create(path);
using var writer = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
writer.WriteStartObject();
writer.WriteNumber("gridYear", 2021);
writer.WriteString("referenceDate", "2021-01-01");
writer.WriteString("source", "Eurostat demo_pjan, demo_gind GBIRTHRT and demo_mlifetable DEATHRATE (95+ shared)");
writer.WriteStartObject("national");
foreach (var (tag, weights) in profiles)
{
    writer.WriteStartArray(tag);
    foreach (var value in weights)
        writer.WriteNumberValue(value);
    writer.WriteEndArray();
}
writer.WriteEndObject();
writer.WriteStartObject("rates");
foreach (var (tag, schedule) in rates)
{
    writer.WriteStartObject(tag);
    writer.WriteNumber("birthsPerThousand", schedule.Births);
    writer.WriteStartArray("mortalityE6");
    foreach (var value in schedule.Deaths)
        writer.WriteNumberValue(value);
    writer.WriteEndArray();
    writer.WriteEndObject();
}
writer.WriteEndObject();
writer.WriteEndObject();

JsonElement Index(string dimension) => dimensions.GetProperty(dimension).GetProperty("category").GetProperty("index");

static decimal Rate(JsonElement data, string indicator, string country, string? age = null)
{
    var sizes = data.GetProperty("size");
    var offset = 0;
    var i = 0;
    foreach (var dimension in data.GetProperty("id").EnumerateArray())
    {
        var name = dimension.GetString()!;
        var key = name switch
        {
            "time" => "2021", "freq" => "A", "indic_de" => indicator, "geo" => country,
            "sex" => "T", "age" when age != null => age,
            _ => throw new InvalidDataException($"Unexpected rate dimension {name}.")
        };
        var index = data.GetProperty("dimension").GetProperty(name).GetProperty("category").GetProperty("index");
        offset = checked(offset * sizes[i++].GetInt32() + index.GetProperty(key).GetInt32());
    }
    return data.GetProperty("value").GetProperty(offset.ToString(System.Globalization.CultureInfo.InvariantCulture)).GetDecimal();
}
