var builder = DistributedApplication.CreateBuilder(args);

#pragma warning disable ASPIRETERMINAL001 // Interactive terminal support is experimental in Aspire.
builder.AddDotnetProject("console", "../SimEngine.Game.Ui.Console/SimEngine.Game.Ui.Console.csproj")
    .WithTerminal()
    .WithExplicitStart();
#pragma warning restore ASPIRETERMINAL001

builder.AddDotnetProject("stride", "../SimEngine.Game.Ui.Stride/SimEngine.Game.Ui.Stride.csproj")
    .WithExplicitStart();

builder.AddDotnetProject("server", "../SimEngine.Game.Ui.Console/SimEngine.Game.Ui.Console.csproj")
    .WithArgs("--server", "--host", "127.0.0.1", "--port", "8110")
    .WithExplicitStart();

var probe = builder.AddDotnetProject("weather-probe", "../SimEngine.Game.Ui.Console/SimEngine.Game.Ui.Console.csproj")
    .WithArgs("--weather-probe")
    .WithExplicitStart();
foreach (var key in new[] { "Cells", "Profile", "Seed", "Start", "DailyFrom", "DailyThrough", "GlobalHeat", "SeaIce", "AirFlow" })
    if (builder.Configuration[$"WeatherProbe:{key}"] is { } value)
        probe.WithEnvironment($"WeatherProbe__{key}", value);

builder.Build().Run();
