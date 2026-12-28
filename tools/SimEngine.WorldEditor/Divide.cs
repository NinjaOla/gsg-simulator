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
            .PaintSurface([84, 85, 108, 109], null, 1800)
            .DrawRange([new(-15, -29), new(-15, 54)], 3200, 250);
        var scenario = project.Scenarios[0];
        var profile = scenario.Environment!;
        Dictionary<uint, string> stations = new()
        {
            [80] = "Open water", [81] = "West coast", [83] = "West divide", [84] = "East divide",
            [85] = "Plateau", [87] = "Lowland", [114] = "Unassigned island",
        };
        return project.SetScenario(0, scenario with
        {
            Name = "Divide", Countries = [new("DIV", "Divide", 1, [1])],
            Environment = profile with
            {
                Stations = [.. stations.Keys.Order()],
                Cells = [.. profile.Cells.Select(c => c with { StationName = stations.GetValueOrDefault(c.CellId) })],
            },
        }) with
        {
            States = [project.States[0] with { Name = "Crosslands", Population = 1_200_000 }],
            // Both poles are open sea and freeze over. With as much CO2 as on Earth today, the ice keeps cooling the planet for decades.
            Planet = project.Planet! with { Weather = project.Planet.Weather with { Co2Ppm = 1000 }, Mountains = [project.Planet.Mountains[0] with { Name = "The Divide" }] },
        };
    }
}
