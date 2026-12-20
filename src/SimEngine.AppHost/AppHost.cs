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

builder.AddDotnetProject("weather-probe", "../SimEngine.Game.Ui.Console/SimEngine.Game.Ui.Console.csproj")
    .WithArgs("--weather-probe")
    .WithEnvironment("WeatherProbe__Cells", builder.Configuration["WeatherProbe:Cells"] ?? "137038,137039,137040,137041,136041,134005")
    .WithExplicitStart();

builder.Build().Run();
