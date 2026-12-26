using System.Text.Json;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class PackageScriptsTests
{
    private static string Manifest()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "installer", "package.elevated.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("installer/package.elevated.json not found above the test folder.");
    }

    [Fact]
    public void TheTraysScriptNamesAreListedInThePackageManifest()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Manifest()));
        var listed = doc.RootElement.GetProperty("scripts").EnumerateArray().Select(s => s.GetProperty("path").GetString()).ToList();

        Assert.Contains(PackageScripts.ServiceInstall, listed);
        Assert.Contains(PackageScripts.ServiceUninstall, listed);
        Assert.Contains("sms-uninstall.ps1", listed);
    }

    [Fact]
    public void TheBrokerAtLogonWriterIsListedInThePackageManifest()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Manifest()));
        var listed = doc.RootElement.GetProperty("scripts").EnumerateArray().Select(s => s.GetProperty("path").GetString()).ToList();

        Assert.Contains(PackageScripts.SetBrokerAtLogon, listed);
    }
}
