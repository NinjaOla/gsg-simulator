using NetTopologySuite.Geometries;

namespace SimEngine.WorldEditor;

public static class Divide
{
    public static WorldProject Create()
    {
        var continent = ClimateGrid.Outline([new(-55, -30), new(35, -30), new(60, -10),
            new(60, 40), new(15, 60), new(-48, 55), new(-58, 30)]);
        var island = GeometryFactory.Default.ToGeometry(new Envelope(78, 87, 18, 27));
        var project = WorldProject.CreatePlanetary("divide", columns: 24)
            .Paint(continent, 1)
            .Paint(island, null, unassigned: true)
            .PaintSurface(0, [84, 85, 108, 109], null, 1800)
            .DrawRange(0, [new(-15, -29), new(-15, 54)], 3200, 60);
        var scenario = project.Scenarios[0];
        var profile = scenario.Environment!;
        Dictionary<uint, string> stations = new()
        {
            [80] = "Open water", [81] = "West coast", [83] = "West divide", [84] = "East divide",
            [85] = "Plateau", [87] = "Lowland", [114] = "Unassigned island",
        };
        return project.SetScenario(0, scenario with
        {
            Name = "Divide (Experimental)", Countries = [new("DIV", "Divide", 1, [1])],
            Environment = profile with
            {
                Stations = [.. stations.Keys.Order()],
                Cells = [.. profile.Cells.Select(c => c with { StationName = stations.GetValueOrDefault(c.CellId) })],
            },
        }) with { States = [project.States[0] with { Name = "Crosslands", Population = 1_200_000 }] };
    }
}
