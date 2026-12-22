using System.Security.Cryptography;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Architecture;

/// <summary>
/// The Debug bootstrap replaces the installed files, so it must replace the repair copy too: service-repair.ps1 copies back whatever
/// differs from that copy. The script runs elevated, so it is checked as text.
/// </summary>
public sealed class DebugBootstrapScriptTests
{
    private static string Script(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("AiDevHelpers.slnx not found."), "scripts", name);
    }

    [Fact]
    public void ItRefreshesTheRepairCopyInAnAdminOnlyFolder()
    {
        var text = File.ReadAllText(Script("bootstrap-debug-install.ps1"));

        Assert.Contains(@"Join-Path $env:ProgramData 'AiDevHelpers\repair'", text, StringComparison.Ordinal);
        Assert.Contains("$repairAcl.SetAccessRuleProtection($true, $false)", text, StringComparison.Ordinal);
        Assert.Contains("Copy-Item -Path (Join-Path $source '*') -Destination $repairRoot -Recurse -Force", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ItsPinMatchesIt()
    {
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Script("bootstrap-debug-install.ps1"))));

        Assert.Equal(File.ReadAllText(Script("bootstrap-debug-install.sha256")).Trim(), hash, ignoreCase: true);
    }
}
