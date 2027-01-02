using AiDevHelpers.MCP.Core;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

// The unsaved-edit check for a .NET rename: the IDE the preferred-IDE setting resolves to is asked with includeLarge, and a
// reply without the capability marker (an older bridge) or with a dirty planned file refuses the rename.
public sealed class DirtyEditCheckTests
{
    private const string CurrentReply = """{"ok":true,"result":{"capability":"dirtyDocuments/2","documents":[{"file":"C:\\work\\App\\Widget.cs","text":"x"}]}}""";
    private const string CurrentClean = """{"ok":true,"result":{"capability":"dirtyDocuments/2","documents":[]}}""";
    private const string OldShape = """{"ok":true,"result":{"documents":[]}}""";

    private static readonly string[] Planned = [@"C:\work\App\Widget.cs", @"C:\work\App\Other.cs"];

    [Fact]
    public void A_reply_without_the_capability_marker_refuses_and_names_the_ide()
    {
        var refusal = DirtyEditCheck.Refusal(Planned, "VsCode", OldShape);

        Assert.NotNull(refusal);
        Assert.Contains("VsCode", refusal);
        Assert.Contains("update", refusal, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_clean_current_reply_allows_the_rename()
    {
        Assert.Null(DirtyEditCheck.Refusal(Planned, "VisualStudio", CurrentClean));
    }

    [Fact]
    public void A_dirty_planned_file_refuses_and_names_the_file()
    {
        var refusal = DirtyEditCheck.Refusal(Planned, "VisualStudio", CurrentReply);

        Assert.NotNull(refusal);
        Assert.Contains("Widget.cs", refusal);
    }

    [Fact]
    public void A_dirty_file_that_is_not_planned_does_not_refuse()
    {
        var reply = """{"ok":true,"result":{"capability":"dirtyDocuments/2","documents":[{"file":"C:\\work\\App\\Unrelated.cs","text":"x"}]}}""";

        Assert.Null(DirtyEditCheck.Refusal(Planned, "VisualStudio", reply));
    }

    [Fact]
    public void Planned_paths_match_a_dirty_file_regardless_of_case()
    {
        var reply = """{"ok":true,"result":{"capability":"dirtyDocuments/2","documents":[{"file":"c:\\WORK\\app\\widget.CS","text":"x"}]}}""";

        Assert.NotNull(DirtyEditCheck.Refusal(Planned, "VisualStudio", reply));
    }

    [Fact]
    public void A_failed_reply_refuses_rather_than_reading_as_clean()
    {
        var failed = """{"ok":false,"error":"Unknown action: dirtyDocuments"}""";

        Assert.NotNull(DirtyEditCheck.Refusal(Planned, "VsCode", failed));
    }
}
