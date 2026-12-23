using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretManifestLoaderTests : IDisposable
{
    private const string Good = "{\"secrets\":[{\"secret\":\"nuget-key\",\"executable\":\"nuget.exe\",\"pin\":\"signer\",\"args\":[\"push\"],\"hosts\":[\"api.nuget.org\"]}]}";

    private readonly string _root = Directory.CreateTempSubdirectory("secret-manifest-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string content)
    {
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "secrets.json"), content);
    }

    [Fact]
    public void NoFileMeansNoEntries()
    {
        var result = SecretManifestLoader.Load(_root);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Manifest!.Entries);
    }

    [Fact]
    public void TheRepoFileIsRead()
    {
        Write(Good);

        Assert.Equal("nuget-key", Assert.Single(SecretManifestLoader.Load(_root).Manifest!.Entries).Secret);
    }

    [Fact]
    public void AMalformedFileIsAnError()
    {
        Write("{ not json");

        var result = SecretManifestLoader.Load(_root);

        Assert.Null(result.Manifest);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void AnOversizeFileIsRefusedWithoutEchoingIt()
    {
        Write("{\"secrets\":[],\"pad\":\"canary-" + new string('x', SecretManifestLoader.MaxBytes) + "\"}");

        var result = SecretManifestLoader.Load(_root);

        Assert.Null(result.Manifest);
        Assert.DoesNotContain("canary", Assert.Single(result.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderThatIsAJunctionIsRefused()
    {
        var outside = Directory.CreateTempSubdirectory("secret-outside-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "secrets.json"), Good);
            var link = Path.Combine(_root, ".aidevhelpers");
            using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
            mklink.WaitForExit();
            Assert.Equal(0, mklink.ExitCode);

            var result = SecretManifestLoader.Load(_root);

            Assert.Null(result.Manifest);
            Directory.Delete(link);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }
}
