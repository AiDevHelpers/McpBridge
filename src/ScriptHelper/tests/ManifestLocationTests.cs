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
