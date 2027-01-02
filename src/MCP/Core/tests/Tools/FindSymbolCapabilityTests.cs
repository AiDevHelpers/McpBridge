using AiDevHelpers.MCP.Core;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

// A bridge whose findSymbol reply lacks the findSymbol/1 marker is too old to answer a rename lookup; so is a bridge that
// rejects the action as unknown. Both refuse. The three pairings (old VS, old VS Code, new extension with an old Roslyn
// helper) all reduce to these reply shapes.
public sealed class FindSymbolCapabilityTests
{
    [Fact]
    public void A_reply_with_the_current_marker_is_accepted()
    {
        var reply = """{"ok":true,"result":{"status":"found","capability":"findSymbol/1","hash":"ab","declarations":[]}}""";

        Assert.Null(FindSymbolCheck.Refusal("VsCode", reply));
    }

    [Fact]
    public void An_old_bridge_reply_without_the_marker_is_refused_and_names_the_ide()
    {
        var reply = """{"ok":true,"result":{"status":"found","hash":"ab","declarations":[]}}""";

        var refusal = FindSymbolCheck.Refusal("VisualStudio", reply);

        Assert.NotNull(refusal);
        Assert.Contains("VisualStudio", refusal);
    }

    [Fact]
    public void An_unknown_action_reply_is_refused()
    {
        var reply = """{"ok":false,"error":"Unknown action: findSymbol"}""";

        Assert.NotNull(FindSymbolCheck.Refusal("VsCode", reply));
    }

    [Fact]
    public void A_stale_reply_with_the_marker_is_accepted_here_and_the_caller_reports_it()
    {
        var reply = """{"ok":true,"result":{"status":"stale","capability":"findSymbol/1","hash":null,"declarations":[]}}""";

        Assert.Null(FindSymbolCheck.Refusal("VsCode", reply));
    }
}
