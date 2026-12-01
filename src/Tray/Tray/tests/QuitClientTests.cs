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
        // A pipe name no service uses, so a running tray on this machine cannot answer. The send gives up instead of hanging.
        var pipe = $"AiDevHelpers.Tray.Test.{Guid.NewGuid():N}";
        var sent = QuitClient.Send(TrayVerb.Started, timeout: TimeSpan.FromMilliseconds(200), pipeName: pipe);

        Assert.False(sent);
    }
}
