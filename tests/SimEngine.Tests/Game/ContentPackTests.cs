using SimEngine.Game.Narrative;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class ContentPackTests
{
    [Fact]
    public void OverrideOnlyAffectsTargetScenarioOnSharedGrid()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
            Write("packs/core/setup/defaults.json", "{}");
            Write("packs/grid/pack.json", """{"id":"grid","version":"1.0"}""");
            Write("packs/grid/worlds/grid4/world.json", """{"provinces":"grid4.geojson"}""");
            Write("packs/grid/worlds/grid4/grid4.geojson", "{}");
            Write("packs/grid/countries.json", "{}");
            Write("packs/grid/scenarios/a/scenario.json", """{"id":"a","name":"A","world":"grid:grid4","countries":"countries.json"}""");
            Write("packs/grid/scenarios/b/scenario.json", """{"id":"b","name":"B","world":"grid:grid4","countries":"countries.json"}""");
            Write("packs/grid/events/base.json", """
                {"schemaVersion":1,"events":[
                  {"id":"fair","trigger":{"type":"yearly"},"effects":[{"type":"event.publish_news","text":"fair"}]},
                  {"id":"race","trigger":{"type":"yearly"},"effects":[{"type":"event.publish_news","text":"race"}]}]}
                """);
            Write("mods/fairs/pack.json", """{"id":"fairs","version":"1.0","targets":["a"]}""");
            Write("mods/fairs/events/changes.json", """
                {"schemaVersion":1,"events":[],"disable":["race"],"replace":[
                  {"id":"fair","trigger":{"type":"monthly"},"effects":[{"type":"event.publish_news","text":"fair"}]}]}
                """);
            var before = ContentPacks.Discover(root.FullName).Select(WorldCatalog.ComputeContentHash).ToArray();
            Write("mods/enabled.json", """["fairs"]""");
            var after = ContentPacks.Discover(root.FullName);
            Assert.Equal(WorldCatalog.ResolvePath(after[0]), WorldCatalog.ResolvePath(after[1]));
            Assert.NotEqual(before[0], WorldCatalog.ComputeContentHash(after[0]));
            Assert.Equal(before[1], WorldCatalog.ComputeContentHash(after[1]));
            Assert.Equal("monthly", Assert.Single(EventCatalog.Load(after[0].EventFiles).Stories).Value.Spec.Trigger.Type);
            var original = EventCatalog.Load(after[1].EventFiles).Stories;
            Assert.Contains("race", original.Keys);
            Assert.Equal("yearly", original["fair"].Spec.Trigger.Type);
        }
        finally
        {
            root.Delete(true);
        }

        void Write(string name, string contents)
        {
            var path = Path.Combine(root.FullName, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, contents);
        }
    }
}
