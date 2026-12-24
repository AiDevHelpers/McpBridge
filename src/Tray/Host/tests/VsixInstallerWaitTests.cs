using Xunit;

namespace AiDevHelpers.Host.Tests;

/// <summary>
/// Start-Process -Wait also waits for every process the child leaves behind, so a helper that VsixInstaller starts and leaves
/// running hangs the script, and Setup with it. The scripts wait for VsixInstaller itself instead.
/// </summary>
public sealed class VsixInstallerWaitTests
{
    private static string[] Lines(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllLines(Path.Combine(dir!.FullName, "scripts", name));
    }

    [Theory]
    [InlineData("install-vs-extension.ps1")]
    [InlineData("update-vs-extension.ps1")]
    [InlineData("clean-install-vs-extension.ps1")]
    public void VsixInstaller_IsNotWaitedForWithItsDescendants(string name)
    {
        var starts = Lines(name)
            .Where(line => !line.TrimStart().StartsWith('#') && line.Contains("Start-Process", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(starts);
        Assert.All(starts, line => Assert.DoesNotContain("-Wait", line, StringComparison.Ordinal));
        Assert.All(starts, line => Assert.Contains("-PassThru", line, StringComparison.Ordinal));
        Assert.Equal(starts.Count, Lines(name).Count(line => line.Contains(".WaitForExit()", StringComparison.Ordinal)));
    }
}
