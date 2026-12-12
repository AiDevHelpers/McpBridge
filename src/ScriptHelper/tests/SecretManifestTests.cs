using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretManifestTests
{
    private static string Manifest(string entry) => "{\"secrets\":[" + entry + "]}";

    private const string Good = "{\"secret\":\"nuget-key\",\"executable\":\"nuget.exe\",\"pin\":\"signer\",\"args\":[\"push\",\"{{arg}}\",\"-Source\",\"https://api.nuget.org/v3/index.json\"],\"hosts\":[\"api.nuget.org\"],\"delivery\":\"stdin\"}";

    private static SecretManifest Parse(string entry) => SecretManifestParser.Parse(Manifest(entry)).Manifest!;

    private static IReadOnlyList<string> Errors(string entry) => SecretManifestParser.Parse(Manifest(entry)).Errors;

    [Fact]
    public void AValidEntryParses()
    {
        var result = SecretManifestParser.Parse(Manifest(Good));

        Assert.Empty(result.Errors);
        var entry = Assert.Single(result.Manifest!.Entries);
        Assert.Equal("nuget-key", entry.Secret);
        Assert.Equal("nuget.exe", entry.Executable);
        Assert.Equal(PinKind.Signer, entry.Pin);
        Assert.Equal("stdin", entry.Delivery);
        Assert.Equal(["api.nuget.org"], entry.Hosts);
    }

    [Theory]
    [InlineData("pwsh.exe")]
    [InlineData("powershell.exe")]
    [InlineData("cmd.exe")]
    [InlineData("dotnet.exe")]
    [InlineData("node.exe")]
    [InlineData("python.exe")]
    [InlineData("python3.exe")]
    [InlineData("msbuild.exe")]
    [InlineData("PWSH")]
    [InlineData("wscript.exe")]
    [InlineData("bash.exe")]
    public void AnInterpreterOrBuildToolCannotBeTheExecutable(string executable)
    {
        var errors = Errors(Good.Replace("nuget.exe", executable));

        Assert.Contains(errors, e => e.Contains("interpreter", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("*.exe")]
    [InlineData("tools\\\\nuget.exe")]
    [InlineData("C:\\\\tools\\\\nuget.exe")]
    [InlineData("a/b.exe")]
    [InlineData("")]
    public void TheExecutableIsABareFileName(string executable)
    {
        Assert.NotEmpty(Errors(Good.Replace("nuget.exe", executable)));
    }

    [Theory]
    [InlineData("\"*\"")]
    [InlineData("\"push\",\"*.nupkg\"")]
    [InlineData("\"push\",\"{{secret:nuget-key}}\"")]
    [InlineData("\"push\",\"--api-key={{secret:other}}\"")]
    public void ArgumentsAreExactOrTemplatesNeverGlobsAndNeverCarryASecret(string args)
    {
        var entry = Good.Replace("\"push\",\"{{arg}}\",\"-Source\",\"https://api.nuget.org/v3/index.json\"", args);

        Assert.NotEmpty(Errors(entry));
    }

    [Theory]
    [InlineData("\"*.nuget.org\"")]
    [InlineData("\"https://api.nuget.org\"")]
    [InlineData("\"api.nuget.org/path\"")]
    [InlineData("\"\"")]
    public void HostsAreExactNames(string hosts)
    {
        Assert.NotEmpty(Errors(Good.Replace("\"api.nuget.org\"", hosts)));
    }

    [Fact]
    public void AtLeastOneHostIsRequired()
    {
        Assert.NotEmpty(Errors(Good.Replace("[\"api.nuget.org\"]", "[]")));
    }

    [Theory]
    [InlineData("\"pin\":\"signer\",", "")]
    [InlineData("\"pin\":\"signer\"", "\"pin\":\"none\"")]
    [InlineData("\"delivery\":\"stdin\"", "\"delivery\":\"env:PATH\"")]
    [InlineData("\"delivery\":\"stdin\"", "\"delivery\":\"env:COMSPEC\"")]
    [InlineData("\"delivery\":\"stdin\"", "\"delivery\":\"file\"")]
    [InlineData("\"secret\":\"nuget-key\"", "\"secret\":\"has space\"")]
    public void AMissingOrUnknownPinDeliveryOrNameIsRefused(string from, string to)
    {
        Assert.NotEmpty(Errors(Good.Replace(from, to)));
    }

    [Fact]
    public void AnEnvironmentVariableDeliveryNeedsAnOrdinaryName()
    {
        var entry = Parse(Good.Replace("\"delivery\":\"stdin\"", "\"delivery\":\"env:NUGET_API_KEY\""));

        Assert.Equal("env:NUGET_API_KEY", entry.Entries[0].Delivery);
    }

    [Fact]
    public void DeliveryDefaultsToStdin()
    {
        var entry = Parse(Good.Replace(",\"delivery\":\"stdin\"", string.Empty));

        Assert.Equal("stdin", entry.Entries[0].Delivery);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"secrets\":{}}")]
    [InlineData("{}")]
    public void AMalformedManifestIsRefusedWithAReason(string json)
    {
        var result = SecretManifestParser.Parse(json);

        Assert.Null(result.Manifest);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void OneBadEntryRefusesTheWholeManifest()
    {
        var result = SecretManifestParser.Parse("{\"secrets\":[" + Good + "," + Good.Replace("nuget.exe", "pwsh.exe") + "]}");

        Assert.Null(result.Manifest);
    }

    [Fact]
    public void TheEntryHashChangesWithEveryField()
    {
        var baseline = Parse(Good).Entries[0].Hash();

        foreach (var changed in new[]
        {
            Good.Replace("nuget-key", "other-key"),
            Good.Replace("nuget.exe", "nuget2.exe"),
            Good.Replace("signer", "hash"),
            Good.Replace("\"push\"", "\"pull\""),
            Good.Replace("api.nuget.org\"]", "api.nuget.org\",\"x.example\"]"),
            Good.Replace("stdin", "env:NUGET_API_KEY"),
        })
        {
            Assert.NotEqual(baseline, Parse(changed).Entries[0].Hash());
        }
    }

    [Fact]
    public void TheEntryHashIgnoresHostOrderAndCase()
    {
        var one = Parse(Good.Replace("[\"api.nuget.org\"]", "[\"a.example\",\"B.example\"]")).Entries[0].Hash();
        var two = Parse(Good.Replace("[\"api.nuget.org\"]", "[\"b.EXAMPLE\",\"a.example\"]")).Entries[0].Hash();

        Assert.Equal(one, two);
    }

    [Fact]
    public void AUseMatchesOnlyTheExactEntry()
    {
        var entry = Parse(Good).Entries[0];
        string[] args = ["push", "app.1.0.0.nupkg", "-Source", "https://api.nuget.org/v3/index.json"];

        Assert.True(entry.Matches("nuget.exe", args, "api.nuget.org", "stdin"));
        Assert.True(entry.Matches("NuGet.EXE", args, "API.NuGet.org", "stdin"));
        Assert.False(entry.Matches("nuget.exe", args, "evil.example", "stdin"));
        Assert.False(entry.Matches("nuget.exe", args, "api.nuget.org", "env:X"));
        Assert.False(entry.Matches("other.exe", args, "api.nuget.org", "stdin"));
        Assert.False(entry.Matches("nuget.exe", [.. args, "--extra"], "api.nuget.org", "stdin"));
        Assert.False(entry.Matches("nuget.exe", ["push", "app.nupkg", "-Source", "https://evil.example/x"], "api.nuget.org", "stdin"));
    }

    [Theory]
    [InlineData("--source")]
    [InlineData("-o")]
    [InlineData("two words")]
    [InlineData("")]
    [InlineData("a*b")]
    public void ATemplateSlotTakesOneOrdinaryValueNotAFlagOrAGlob(string value)
    {
        var entry = Parse(Good).Entries[0];

        Assert.False(entry.Matches("nuget.exe", ["push", value, "-Source", "https://api.nuget.org/v3/index.json"], "api.nuget.org", "stdin"));
    }
}
