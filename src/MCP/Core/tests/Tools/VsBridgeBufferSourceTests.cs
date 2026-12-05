using AiDevHelpers.Bridge;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class VsBridgeBufferSourceTests
{
    private const string Solution = @"C:\work\App.sln";

    private static VsInstance Instance(string ide, string? solution) =>
        new(1234, "AiDevHelpers.VS.1234", solution, DateTime.UtcNow, ide, []);

    private static string Reply(string documents) => "{\"ok\":true,\"result\":{\"documents\":" + documents + "}}";

    [Fact]
    public void NoInstanceWithTheSolutionOpenMeansNoCall()
    {
        var calls = 0;
        var source = new VsBridgeBufferSource(() => [Instance("VisualStudio", @"C:\other\Other.sln")], (_, _) => { calls++; return string.Empty; });

        Assert.Empty(source.GetDirty(Solution));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void DirtyDocumentsFromEachOpenIdeAreMerged()
    {
        var source = new VsBridgeBufferSource(
            () => [Instance("VisualStudio", Solution), Instance("VsCode", Solution)],
            (_, ide) => ide == "VisualStudio"
                ? Reply("[{\"file\":\"C:\\\\work\\\\A.cs\",\"text\":\"class A {}\"}]")
                : Reply("[{\"file\":\"C:\\\\work\\\\B.cs\",\"text\":\"class B {}\"}]"));

        var dirty = source.GetDirty(Solution);

        Assert.Equal(2, dirty.Count);
        Assert.Contains(dirty, d => d.Path == @"C:\work\A.cs" && d.Text == "class A {}");
        Assert.Contains(dirty, d => d.Path == @"C:\work\B.cs" && d.Text == "class B {}");
    }

    [Fact]
    public void AFailedOrGarbledReplyContributesNothing()
    {
        var source = new VsBridgeBufferSource(
            () => [Instance("VisualStudio", Solution), Instance("VsCode", Solution)],
            (_, ide) => ide == "VisualStudio" ? "{\"ok\":false,\"error\":\"unknown action\"}" : "not json");

        Assert.Empty(source.GetDirty(Solution));
    }
}
