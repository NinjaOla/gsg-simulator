using SimEngine.Client;
using SimEngine.Contracts;
using Xunit;

namespace SimEngine.Server.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void CountryFormsUseOneCapturedTagAndFallBackToShortName()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var directory = root.CreateSubdirectory("en");
            File.WriteAllText(Path.Combine(directory.FullName, "names.json"), """
                {
                  "title": "{country.tag}: {country} / {country.short} / {country.formal} / {country.adjective}",
                  "event": "{country.funnyname} hosts!",
                  "country.NOR.funnyname": "The Viking Empire",
                  "country.SWE.funnyname": "The Meatball Kingdom",
                  "country.NOR": "Norway",
                  "country.NOR.formal": "The Norwegian Empire",
                  "country.NOR.adjective": "Norwegian",
                  "country.DEU": "Germany"
                }
                """);
            var labels = LocalizationCatalog.Load("en", root.FullName);
            var args = new LocalizationArguments("NOR", "Original", 0, 0);
            Assert.Equal("The Viking Empire hosts!", labels.Format("event", arguments: args));
            Assert.Equal("The Meatball Kingdom hosts!", labels.Format("event", arguments: args with { Tag = "SWE" }));
            Assert.Equal("Germany hosts!", labels.Format("event", arguments: args with { Tag = "DEU" }));
            Assert.Equal("NOR: Norway / Norway / The Norwegian Empire / Norwegian", labels.Format("title", arguments: args));
            Assert.Equal("DEU: Germany / Germany / Germany / Germany",
                labels.Format("title", arguments: args with { Tag = "DEU" }));
            Assert.Equal("ABC: Original / Original / Original / Original",
                labels.Format("title", arguments: args with { Tag = "ABC" }));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void FallbackTemplatesUseLocalReferencesAndCulture()
    {
        var args = new LocalizationArguments("DEU", "Germany", 123456, 9876);
        var german = LocalizationCatalog.Load("de-DE");
        Assert.Equal("Staatskasse: 1.234,56", german.Format("ui.country.funds", arguments: args));
        Assert.Equal("Bevölkerung: 9.876", german.Format("ui.country.population", arguments: args));
        Assert.Equal("Deutschland", german.Format("ui.country.title", arguments: args));
        Assert.Equal("Treasury: 1,234.56", LocalizationCatalog.Load("en-US").Format("ui.country.funds", arguments: args));
        Assert.Equal("{@common.cancel}", german.Format("ui.country.title",
            new Dictionary<string, object> { ["country"] = "{@common.cancel}" }));
    }

    [Theory]
    [InlineData("""{"b":"{@missing}"}""")]
    [InlineData("""{"b":"{@a}"}""")]
    [InlineData("""{"b":"ok","a":"duplicate"}""")]
    public void InvalidCrossFileReferencesFailAtLoad(string json)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var language = root.CreateSubdirectory("en");
            File.WriteAllText(Path.Combine(language.FullName, "common.json"), """{"a":"{@b}"}""");
            File.WriteAllText(Path.Combine(language.CreateSubdirectory("ui").FullName, "menu.json"), json);
            Assert.Throws<InvalidDataException>(() => LocalizationCatalog.Load("en", root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
