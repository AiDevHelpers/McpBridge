using AiDevHelpers.Tray.Contracts;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class QuitClientTests
{
    [Fact]
    public void QuitMessageCarriesTheVerbSidAndSession()
    {
        var line = QuitClient.Message(TrayVerb.Quit, "S-1-5-21-1-2-3-1001", 4);

        Assert.Equal(new TrayMessage(TrayVerb.Quit, "S-1-5-21-1-2-3-1001", 4), TrayMessage.Parse(line));
    }

    [Fact]
    public void SendReturnsFalseWhenNoServiceListens()
    {
        // No service runs in the test session, so the pipe does not exist. The send gives up instead of hanging.
        var sent = QuitClient.Send(TrayVerb.Started, timeout: TimeSpan.FromMilliseconds(200));

        Assert.False(sent);
    }
}
