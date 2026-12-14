using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ToolWindowStyleTests
{
    private const int WsExAppWindow = 0x00040000;
    private const int WsExToolWindow = 0x00000080;

    [Fact]
    public void ATrayOwnerWindowIsAToolWindowAndNotAnAppWindow()
    {
        // Alt-Tab lists top-level app windows: a tray owner must drop WS_EX_APPWINDOW and carry WS_EX_TOOLWINDOW.
        var style = ToolWindowStyle.Apply(0x00000100 | WsExAppWindow);

        Assert.NotEqual(0, style & WsExToolWindow);
        Assert.Equal(0, style & WsExAppWindow);
    }

    [Fact]
    public void OtherExtendedStyleBitsAreKept()
    {
        const int wsExTopmost = 0x00000008;

        var style = ToolWindowStyle.Apply(wsExTopmost | WsExAppWindow);

        Assert.NotEqual(0, style & wsExTopmost);
    }
}
