using System.Collections.Concurrent;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>
/// A handle closed twice can close whatever was opened in between under the same number: a mutex, a file or a pipe that belongs
/// to other code in the broker.
/// </summary>
[Collection("Process timeouts")]
public sealed class LauncherHandleTests
{
    [RequiresInteractiveShellFact]
    public async Task ARun_ClosesEachHandleOnce()
    {
        var events = new ConcurrentQueue<(IntPtr Handle, bool Open)>();
        DeElevatedLauncher.Opened.Value = h => events.Enqueue((h, true));
        DeElevatedLauncher.Closing.Value = h => events.Enqueue((h, false));
        var findstr = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "findstr.exe");

        new DeElevatedLauncher().Run(findstr, ["^"], null, "line\r\n", TimeSpan.FromSeconds(20));
        // The pipe readers and the writer run on their own threads and close their own handles.
        await Task.Delay(500);

        var open = new HashSet<IntPtr>();
        var closedWhenNotOpen = new List<IntPtr>();
        foreach (var (handle, opened) in events)
        {
            if (opened)
                open.Add(handle);
            else if (!open.Remove(handle))
                closedWhenNotOpen.Add(handle);
        }

        Assert.NotEmpty(events);
        Assert.Empty(closedWhenNotOpen);
    }
}
