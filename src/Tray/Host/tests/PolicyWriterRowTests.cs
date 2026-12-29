using AiDevHelpers.Host;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class PolicyWriterRowTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "policyrow-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void ARowsAllowIsStoredBecauseItsAbsenceMeansTheDefault()
    {
        Assert.True(PolicyWriter.SetPlugin(folder, "acme.x/wipe", "allow").Ok);
        Assert.Equal("allow", PolicyWriter.Read(folder)["acme.x/wipe"]);
        Assert.False(PolicyWriter.SetPlugin(folder, "acme.x/a/b", "allow").Ok);
        Assert.True(PolicyWriter.SetPlugin(folder, "acme.x/wipe", null).Ok);
        Assert.Empty(PolicyWriter.Read(folder));
    }
}
