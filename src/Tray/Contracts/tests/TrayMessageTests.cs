using AiDevHelpers.Tray.Contracts;
using Xunit;

namespace AiDevHelpers.Tray.Contracts.Tests;

public sealed class TrayMessageTests
{
    [Fact]
    public void Quit_RoundTrips()
    {
        var line = TrayMessage.Format(TrayVerb.Quit, "S-1-5-21-1", 7);

        var parsed = TrayMessage.Parse(line);

        Assert.Equal(new TrayMessage(TrayVerb.Quit, "S-1-5-21-1", 7), parsed);
    }

    [Fact]
    public void Started_RoundTrips()
    {
        var parsed = TrayMessage.Parse(TrayMessage.Format(TrayVerb.Started, "S-1-5-21-1", 3));

        Assert.Equal(TrayVerb.Started, parsed!.Verb);
    }

    [Theory]
    [InlineData("shutdown S-1-5-21-1 7")]
    [InlineData("quit")]
    [InlineData("quit S-1-5-21-1 notanumber")]
    [InlineData("")]
    public void UnknownOrMalformed_IsRejected(string line)
    {
        Assert.Null(TrayMessage.Parse(line));
    }
}
