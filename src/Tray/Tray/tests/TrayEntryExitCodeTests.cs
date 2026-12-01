using AiDevHelpers.Tray.Contracts;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class TrayEntryExitCodeTests
{
    [Fact]
    public void CrashGuardTrippedCode_IsThree()
    {
        Assert.Equal(3, TrayExitCodes.CrashGuardTripped);
    }

    [Fact]
    public void TrayEntryReturnsTheSharedCodeOnAGuardTrip()
    {
        // The guard trip path returns the shared constant (TrayEntry.Run). The source must not keep a literal.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Tray", "Tray", "src", "TrayEntry.cs"));
        Assert.Contains("return TrayExitCodes.CrashGuardTripped;", source);
        Assert.DoesNotContain("return 1;", source);
    }

    // Walks up from the test binaries to the folder that holds AiDevHelpers.slnx.
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("AiDevHelpers.slnx not found above the test binaries.");
    }
}
