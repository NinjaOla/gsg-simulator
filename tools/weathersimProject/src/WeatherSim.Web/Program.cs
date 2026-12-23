using System.Text.Json;
using WeatherSim;
using WeatherSim.Web;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.SetMinimumLevel(LogLevel.Warning);
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5080");
builder.Services.AddSingleton<SimHost>();
builder.Services.AddHostedService(s => s.GetRequiredService<SimHost>());

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/world", (SimHost sim) => sim.Describe());
app.MapGet("/api/ground", (SimHost sim) => Results.Bytes(sim.Ground(), "application/octet-stream"));
app.MapGet("/api/frame", (SimHost sim, string layer) =>
    Frames.Names.Contains(layer) ? Results.Bytes(sim.Read(w => Frames.Build(w, layer)), "application/octet-stream") : Results.NotFound());
app.MapGet("/api/cell", (SimHost sim, float lat, float lon) => sim.Read(w => CellReport.For(w, lat, lon)));
app.MapPost("/api/run", (SimHost sim, RunRequest r) => { sim.Run(r.Playing, r.HoursPerSecond, r.Step); return Results.NoContent(); });
app.MapPost("/api/whatif", (SimHost sim, WhatIf q) => { sim.Apply(q); return sim.Describe(); });
app.MapPost("/api/restart", (SimHost sim) => { sim.Restart(); return sim.Describe(); });

Console.WriteLine("WeatherSim is running. Open the address below; Ctrl+C stops it.");
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine("  " + string.Join(", ", app.Urls)));
app.Run();

record RunRequest(bool Playing, float HoursPerSecond, int Step);
