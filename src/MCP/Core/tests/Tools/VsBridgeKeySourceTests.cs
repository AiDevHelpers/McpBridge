using AiDevHelpers.Bridge;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class VsBridgeKeySourceTests
{
    private const string Solution = @"C:\work\App.sln";
    private const string File = @"C:\work\src\Auth.cs";

    private static VsInstance Instance(string ide, string? solution) =>
        new(1234, "AiDevHelpers.VS.1234", solution, DateTime.UtcNow, ide, []);

    private static string Reply(string files) => "{\"ide\":\"VisualStudio\",\"instance_pid\":1234,\"ok\":true,\"result\":{\"files\":" + files + "}}";

    [Fact]
    public void NoInstanceWithTheSolutionOpenMeansNoAnswerAndNoCall()
    {
        var calls = 0;
        var source = new VsBridgeKeySource(() => [Instance("VisualStudio", @"C:\other\Other.sln"), Instance("VsCode", Solution)], (_, _) => { calls++; return string.Empty; });

        Assert.Null(source.GetKeys(Solution, File));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void KeysFromTheOpenInstanceAreReturnedAsHints()
    {
        var source = new VsBridgeKeySource(() => [Instance("VisualStudio", Solution)], (_, _) =>
            Reply("[{\"file\":\"C:\\\\work\\\\src\\\\Auth.cs\",\"keys\":[{\"key\":\"M:N.C.M(System.String)\",\"name\":\"M\",\"line\":7}]}]"));

        var hints = source.GetKeys(Solution, File);

        var hint = Assert.Single(hints!);
        Assert.Equal(new SymbolKeyHintShape("M:N.C.M(System.String)", "M", 7), new SymbolKeyHintShape(hint.Key, hint.Name, hint.Line));
    }

    [Fact]
    public void AFileTheSolutionDoesNotContainGivesNoAnswer()
    {
        var source = new VsBridgeKeySource(() => [Instance("VisualStudio", Solution)], (_, _) => Reply("[]"));

        Assert.Null(source.GetKeys(Solution, File));
    }

    [Fact]
    public void AFailedCallThrowsSoTheIndexStopsAskingForTheRun()
    {
        var source = new VsBridgeKeySource(() => [Instance("VisualStudio", Solution)], (_, _) => "{\"ok\":false,\"error\":\"Could not reach Visual Studio instance 1234\"}");

        Assert.Throws<InvalidOperationException>(() => source.GetKeys(Solution, File));
    }

    private sealed record SymbolKeyHintShape(string Key, string Name, int Line);
}
