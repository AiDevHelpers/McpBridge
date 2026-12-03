using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

public sealed class ShimLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "shim-log-" + Guid.NewGuid().ToString("N"));
    private readonly string _saved = ShimLog.Path;

    public ShimLogTests()
    {
        ShimLog.Path = Path.Combine(_folder, "shim.log");
    }

    public void Dispose()
    {
        ShimLog.Path = _saved;
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void AFingerprintIsEightHexDigitsAndNotTheToken()
    {
        const string token = "secret-access-token-value";

        var print = ShimLog.Fingerprint(token);

        Assert.Equal(8, print.Length);
        Assert.Matches("^[0-9A-F]{8}$", print);
        Assert.DoesNotContain(token, print);
    }

    [Fact]
    public void WrittenLinesCarryTheMessageAndNeverTheToken()
    {
        ShimLog.Write("token loaded fingerprint=" + ShimLog.Fingerprint("abc"));

        var text = File.ReadAllText(ShimLog.Path);
        Assert.Contains("token loaded fingerprint=", text);
        Assert.DoesNotContain("abc\"", text);
    }
}
