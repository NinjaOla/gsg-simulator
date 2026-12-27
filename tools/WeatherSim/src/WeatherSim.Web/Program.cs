using System.Text.Json;
using WeatherSim;
using WeatherSim.Geography;
using WeatherSim.Maps;
using WeatherSim.Web;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.SetMinimumLevel(LogLevel.Warning);
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5080");
builder.Services.AddSingleton<SimHost>();
builder.Services.AddHostedService(s => s.GetRequiredService<SimHost>());

var app = builder.Build();
var zones = PlanetData.Earth.Zones.ToList();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/world", (SimHost sim) => sim.Describe());
app.MapGet("/api/ground", (SimHost sim) => Results.Bytes(sim.Ground(), "application/octet-stream"));
app.MapGet("/api/frame", (SimHost sim, string layer) =>
    Frames.Names.Contains(layer) ? Results.Bytes(sim.Read(w => Frames.Build(w, layer)), "application/octet-stream") : Results.NotFound());
app.MapGet("/api/cell", (SimHost sim, float lat, float lon) => sim.Read(w => PlaceReport.For(w, lat, lon)));
app.MapPost("/api/run", (SimHost sim, RunRequest r) => { sim.Run(r.Playing, r.HoursPerSecond, r.Step); return Results.NoContent(); });
app.MapPost("/api/whatif", (SimHost sim, WhatIf q) => { sim.Apply(q); return sim.Describe(); });
app.MapPost("/api/command", (SimHost sim, CommandRequest r) => new { reply = sim.Command(r.Text ?? "") });
app.MapGet("/api/plates", () => new
{
    edges = PlanetData.Earth.Edges.Select(e => new object[] { e.Lat1, e.Lon1, e.Lat2, e.Lon2, e.Kind, e.Zone == null ? -1 : zones.IndexOf(e.Zone) }),
    zones = zones.Select(z => new { z.Name, ring = z.RingOfFire, quake = z.QuakePercent, largestQuake = z.LargestQuake, eruption = z.EruptionPercent, z.LargestEruption }),
    volcanoes = PlanetData.Earth.Volcanoes.Select(v => new object[] { v.Name, v.Lat, v.Lon, zones.IndexOf(v.Zone) }),
});
app.MapGet("/api/forecast", (SimHost sim, float? lat, float? lon) => sim.Outlooks(lat, lon));
app.MapPost("/api/forecast", (SimHost sim, LookRequest r) => new { reply = sim.LookAhead(r.Months) });
app.MapPost("/api/restart", (SimHost sim) => { sim.Restart(); return sim.Describe(); });

Console.WriteLine("WeatherSim is running. Open the address below; Ctrl+C stops it.");
app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine("  " + string.Join(", ", app.Urls));
    Console.WriteLine("Type help for commands, for example: quake 3.3 96 9.1");
    // Reads commands typed in this window. Ends by itself when there is no keyboard, as in a background service.
    var sim = app.Services.GetRequiredService<SimHost>();
    new Thread(() => { while (Console.ReadLine() is { } line) if (line.Trim().Length > 0) Console.WriteLine(sim.Command(line)); }) { IsBackground = true }.Start();
});
app.Run();

record CommandRequest(string? Text);
record LookRequest(int Months);
record RunRequest(bool Playing, float HoursPerSecond, int Step);
