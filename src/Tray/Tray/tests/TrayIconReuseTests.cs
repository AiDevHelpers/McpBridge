using System.Drawing;
using System.Threading;
using H.NotifyIcon;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class TrayIconReuseTests
{
    [Fact]
    public void A_state_icon_can_be_shown_again_after_the_tray_replaced_it()
    {
        // The tray shows its state icons over and over. H.NotifyIcon disposes an icon when it is replaced,
        // so the tray must not hand it the same Icon object again: that threw ObjectDisposedException in the tray.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var taskbar = new TaskbarIcon();

                // Each change gets its own Icon, as the tray does: a replaced icon is disposed by the library.
                taskbar.Icon = (Icon)SystemIcons.Application.Clone();
                taskbar.Icon = (Icon)SystemIcons.Information.Clone();
                taskbar.Icon = (Icon)SystemIcons.Application.Clone();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
    }
}
