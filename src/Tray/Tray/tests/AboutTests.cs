using System.IO.Compression;
using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class AboutTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "about-tests", Guid.NewGuid().ToString("N"));

    public AboutTests() => Directory.CreateDirectory(Path.Combine(_folder, "extensions"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private void MakeVsix(string name, string entry, string content)
    {
        using var zip = ZipFile.Open(Path.Combine(_folder, "extensions", name), ZipArchiveMode.Create);
        var item = zip.CreateEntry(entry);
        using var writer = new StreamWriter(item.Open());
        writer.Write(content);
    }

    [Fact]
    public void A_component_that_is_missing_says_so()
    {
        var info = AboutInfo.Read(_folder);

        var host = info.Components.Single(c => c.File == "AiDevHelpers.Host.exe");
        Assert.Null(host.Version);
    }

    [Fact]
    public void A_component_file_without_version_data_has_no_version()
    {
        File.WriteAllText(Path.Combine(_folder, "AiDevHelpers.Host.exe"), "not an exe");

        var info = AboutInfo.Read(_folder);

        Assert.Null(info.Components.Single(c => c.File == "AiDevHelpers.Host.exe").Version);
        Assert.True(info.Components.Single(c => c.File == "AiDevHelpers.Host.exe").Found);
    }

    [Fact]
    public void The_vs_code_extension_version_is_read_from_the_vsix()
    {
        MakeVsix("aidevhelpers-vscode.vsix", "extension/package.json", """{"name":"aidevhelpers","version":"1.4.2"}""");

        var info = AboutInfo.Read(_folder);

        Assert.Equal("1.4.2", info.Components.Single(c => c.File == "aidevhelpers-vscode.vsix").Version);
    }

    [Fact]
    public void The_visual_studio_extension_version_is_read_from_the_vsix_manifest()
    {
        MakeVsix(
            "AiDevHelpers.Installers.Vs2026.Installer.vsix",
            "extension.vsixmanifest",
            """<PackageManifest><Metadata><Identity Id="x" Version="2.0.7" Publisher="p"/></Metadata></PackageManifest>""");

        var info = AboutInfo.Read(_folder);

        Assert.Equal("2.0.7", info.Components.Single(c => c.File == "AiDevHelpers.Installers.Vs2026.Installer.vsix").Version);
    }

    [Fact]
    public void A_broken_vsix_gives_no_version_and_does_not_throw()
    {
        File.WriteAllText(Path.Combine(_folder, "extensions", "aidevhelpers-vscode.vsix"), "not a zip");

        var info = AboutInfo.Read(_folder);

        Assert.Null(info.Components.Single(c => c.File == "aidevhelpers-vscode.vsix").Version);
    }

    [Fact]
    public void The_trays_own_version_comes_from_its_assembly_and_drops_the_build_suffix()
    {
        var info = AboutInfo.Read(_folder);

        Assert.False(string.IsNullOrWhiteSpace(info.Version));
        Assert.DoesNotContain('+', info.Version);
    }

    [Fact]
    public void Diagnostics_lists_versions_service_state_and_instances()
    {
        MakeVsix("aidevhelpers-vscode.vsix", "extension/package.json", """{"version":"1.4.2"}""");
        var info = AboutInfo.Read(_folder);
        var instances = new[] { new InstanceRow(4242, "VsCode", "McpBridge", "wip", @"C:\Users\someone\src\McpBridge", null, "someone") };

        var text = AboutDiagnostics.Build(info, ServiceState.Running, instances, "someone", @"C:\Users\someone");

        Assert.Contains(info.Version, text);
        Assert.Contains("1.4.2", text);
        Assert.Contains("Running", text);
        Assert.Contains("4242", text);
        Assert.Contains("VsCode", text);
    }

    [Fact]
    public void Diagnostics_hides_the_user_name_and_profile_folder()
    {
        var info = AboutInfo.Read(_folder);
        var instances = new[] { new InstanceRow(1, "VisualStudio", "r", "b", @"C:\Users\someone\src\McpBridge\x.sln", null, "someone") };

        var text = AboutDiagnostics.Build(info, ServiceState.Stopped, instances, "someone", @"C:\Users\someone");

        Assert.DoesNotContain("someone", text);
        Assert.Contains(@"%USERPROFILE%\src\McpBridge\x.sln", text);
    }

    [Fact]
    public void Diagnostics_works_with_no_instances()
    {
        var info = AboutInfo.Read(_folder);

        var text = AboutDiagnostics.Build(info, ServiceState.NotInstalled, [], "someone", @"C:\Users\someone");

        Assert.Contains("NotInstalled", text);
    }

    [Fact]
    public void The_links_are_https_and_name_the_repo()
    {
        var info = AboutInfo.Read(_folder);

        Assert.All(info.Links, link => Assert.StartsWith("https://", link.Url));
        Assert.Contains(info.Links, link => link.Url.Contains("github.com/AiDevHelpers/McpBridge"));
    }
}
