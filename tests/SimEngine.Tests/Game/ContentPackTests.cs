using SimEngine.Game.Narrative;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class ContentPackTests
{
    [Fact]
    public void AddOnOnlyAffectsItsTargetOnASharedMap()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
            Write("packs/core/rules.json", """{"startDate":"2000-01-01","annualGrowthRateE6":0,"monthlyProductionE2":0,"initialTreasuryE2":0}""");
            Write("packs/grid/pack.json", """{"id":"grid","version":"1.0"}""");
            Write("packs/grid/universe.json", """{"home":"globe","bodies":["globe"]}""");
            Write("packs/grid/bodies/globe/body.json", """{"name":"Globe","radiusKm":6371,"provinces":"map.geojson"}""");
            Write("packs/grid/bodies/globe/map.geojson", "{}");
            Write("packs/a/pack.json", """{"id":"a","version":"1.0","requires":["grid"],"playable":true}""");
            Write("packs/b/pack.json", """{"id":"b","version":"1.0","requires":["grid"],"playable":true}""");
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
            var before = WorldCatalog.Browse(root.FullName).Select(WorldCatalog.ComputeContentHash).ToArray();
            Write("mods/enabled.json", """["fairs"]""");
            var after = WorldCatalog.Browse(root.FullName);
            Assert.Equal(after[0].MapPath, after[1].MapPath);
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
