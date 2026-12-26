using SimEngine.Game.Ui.Console;
using Xunit;

namespace SimEngine.Tests.GameUiConsole;

public sealed class ServerModeTests
{
    [Theory]
    [InlineData(false, "--server")]
    [InlineData(true, "--server", "--gpu")]
    [InlineData(true, "--gpu", "--server", "--host", "127.0.0.1", "--port", "8111")]
    public void GpuIsOffUnlessAskedFor(bool expected, params string[] args)
    {
        Assert.True(ServerMode.TryParseOptions(args, out var options, out var error), error);
        Assert.Equal(expected, options.UseGpu);
        Assert.Single(options.Listen);
    }

    [Fact]
    public void GpuTakesNoValue()
    {
        Assert.False(ServerMode.TryParseOptions(["--server", "--gpu", "true"], out _, out var error));
        Assert.Contains("'true'", error, StringComparison.Ordinal);
    }
}
