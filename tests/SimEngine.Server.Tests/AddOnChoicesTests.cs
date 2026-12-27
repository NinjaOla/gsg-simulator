using SimEngine.Client;
using Xunit;

namespace SimEngine.Server.Tests;

public sealed class AddOnChoicesTests
{
    [Fact]
    public void ChoicesAreRememberedPerGame_AndABrokenFileIsIgnored()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "gsg", "add-ons.json");
            Assert.Empty(AddOnChoices.Load(path));
            AddOnChoices.Remember(path, "earth", ["b", "a"]);
            AddOnChoices.Remember(path, "grid4", ["c"]);
            AddOnChoices.Remember(path, "grid4", []);
            Assert.Equal(["b", "a"], AddOnChoices.Load(path)["earth"]);
            Assert.Empty(AddOnChoices.Load(path)["grid4"]);
            File.WriteAllText(path, "{ broken");
            Assert.Empty(AddOnChoices.Load(path));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
