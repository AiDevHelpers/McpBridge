using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class ManifestLocationTests : IDisposable
{
    private const string Manifest = "{ \"scripts\": [ { \"path\": \"a.ps1\", \"pins\": [\"a.sha256\"] } ] }";

    private readonly string _root = Directory.CreateTempSubdirectory("manifest-place-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void TheManifestIsReadFromTheAiDevHelpersFolder()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "elevated.json"), Manifest);

        Assert.NotNull(Allowlist.PinsFor(_root, "a.ps1"));
    }

    [Fact]
    public void AManifestAtTheOldPlaceIsIgnored()
    {
        File.WriteAllText(Path.Combine(_root, ".elevated.json"), Manifest);

        Assert.Null(Allowlist.PinsFor(_root, "a.ps1"));
    }
}

// Red tests for unit 2: the manifests that name the install scripts take the staging token, never a wildcard.
public sealed class SourceFolderManifestTests
{
    private const string StagingToken = "%ProgramData%\\AiDevHelpersStaging";

    public static IEnumerable<object[]> ManifestFiles() => new[]
    {
        new object[] { "installer/package.elevated.json" },
        new object[] { ".aidevhelpers/elevated.json" },
    };

    [Theory]
    [MemberData(nameof(ManifestFiles))]
    public void Install_scripts_in_the_manifest_take_the_staging_token(string relPath)
    {
        var manifest = ManifestParser.Parse(File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', '\\'))));
        Assert.True(manifest.Ok);

        var matched = 0;
        foreach (var entry in manifest.Entries)
        {
            var flag = Path.GetFileName(entry.Path) switch
            {
                "service-install.ps1" or "service-reinstall.ps1" => "-SourceFolder",
                "bootstrap-debug-install.ps1" => "-PackageDir",
                _ => null,
            };
            if (flag is null)
                continue;

            matched++;
            Assert.Equal(new[] { flag, StagingToken }, entry.Args);
        }

        Assert.True(matched > 0, $"{relPath} names no install script");
    }

    [Fact]
    public void The_build_package_manifest_takes_the_staging_token()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "build-package.ps1"));

        Assert.Contains("'-SourceFolder', '%ProgramData%\\AiDevHelpersStaging'", text, StringComparison.Ordinal);
        Assert.DoesNotContain("'-SourceFolder', '*'", text, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repo root was not found above the test output");
    }
}
