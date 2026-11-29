using Xunit;

namespace AiDevHelpers.Host.Tests;

/// <summary>The Inno script must not start the tray at logon: the watchdog does that. It removes a stale Run value instead.</summary>
public sealed class InstallerScriptTests
{
    private static string Script()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllText(Path.Combine(dir!.FullName, "installer", "AiDevHelpers.iss"));
    }

    private static IEnumerable<string> RunLines() =>
        Script().Split('\n').Where(line => line.Contains(@"CurrentVersion\Run", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Installer_HasNoRunKeyValueWrite()
    {
        Assert.DoesNotContain(RunLines(), line => line.Contains("ValueData", StringComparison.Ordinal));
    }

    [Fact]
    public void Installer_DeletesAStaleRunValue()
    {
        var line = Assert.Single(RunLines());
        // A whole "deletevalue" flag, not the "uninsdeletevalue" flag, which only runs on uninstall.
        Assert.Matches(@"Flags:\s*[^;]*\bdeletevalue\b", line);
        Assert.Contains("ValueName: \"AiDevHelpers\"", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Installer_HeaderDoesNotClaimTheRunValue()
    {
        Assert.DoesNotContain("per-user Run value", Script(), StringComparison.Ordinal);
    }
}
