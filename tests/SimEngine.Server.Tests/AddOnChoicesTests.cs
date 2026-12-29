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
            AddOnChoices.Remember(path, "earth-old", ["b", "a"]);
            AddOnChoices.Remember(path, "test-square", ["c"]);
            AddOnChoices.Remember(path, "test-square", []);
            Assert.Equal(["b", "a"], AddOnChoices.Load(path)["earth-old"]);
            Assert.Empty(AddOnChoices.Load(path)["test-square"]);
            File.WriteAllText(path, "{ broken");
            Assert.Empty(AddOnChoices.Load(path));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
