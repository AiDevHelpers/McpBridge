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

    private static string Read(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    [Fact]
    public void Installer_SetsUpTheServiceThenTheBroker_AndReportsAFailure()
    {
        var script = Script();
        var service = script.IndexOf("RunSetupScript('service-install.ps1'", StringComparison.Ordinal);
        var broker = script.IndexOf("RunSetupScript('script-helper-install.ps1'", StringComparison.Ordinal);

        Assert.True(service >= 0 && broker > service, "service-install must run, then script-helper-install");
        Assert.Contains("ResultCode <> 0", script, StringComparison.Ordinal);
        // [Run] ignores exit codes, so the setup scripts must not be started there.
        Assert.DoesNotContain("Filename: \"powershell.exe\"; Parameters: \"-NoProfile -ExecutionPolicy Bypass -File \"\"{tmp}", script, StringComparison.Ordinal);
    }

    [Fact]
    public void BrokerSetup_AlsoRefreshesTheTools() =>
        Assert.Contains("& $scripthelper tools --approved-in-chat", Read(Path.Combine("scripts", "script-helper-install.ps1")), StringComparison.Ordinal);

    [Fact]
    public void InstallerBuild_PinsTheExeItPackages()
    {
        var build = Read(Path.Combine("scripts", "build-installer.ps1"));

        Assert.Contains("Join-Path $pkg 'broker\\AiDevHelpers.OpenSolution.exe'", build, StringComparison.Ordinal);
        Assert.DoesNotContain("'script-helper-install.sha256', 'open-solution.sha256'", build, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePackage_HoldsTheDatabaseTool() =>
        Assert.Contains(@"'src\Helpers\Data\Database.Sqlite\tool\AiDevHelpers.Data.Database.Tool.csproj'", Read(Path.Combine("scripts", "build-package.ps1")), StringComparison.Ordinal);
}
