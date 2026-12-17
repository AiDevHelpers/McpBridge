using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class IdeEditApplierTests
{
    private const string File = @"F:\x\Program.cs";

    [Fact]
    public void An_applied_reply_is_ok_with_the_match_count()
    {
        var reply = """{"ok":true,"result":{"planned":false,"applied":{"files":[{"file":"F:\\x\\Program.cs","matches":2}],"skipped":[]},"failed":[]}}""";

        var r = IdeEditApplier.Interpret(reply, File);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(2, r.LinesChanged);
    }

    [Fact]
    public void A_file_skipped_for_unsaved_IDE_changes_is_refused_not_written()
    {
        var reply = """{"ok":true,"result":{"planned":false,"applied":{"files":[],"skipped":[{"file":"F:\\x\\Program.cs","reason":"Open with unsaved changes"}]},"failed":[]}}""";

        var r = IdeEditApplier.Interpret(reply, File);

        Assert.False(r.Ok);
        Assert.Contains("unsaved", r.Error);
    }

    [Fact]
    public void An_IDE_error_reply_is_refused_with_its_message()
    {
        var reply = """{"ok":false,"error":"No Visual Studio instance is running."}""";

        var r = IdeEditApplier.Interpret(reply, File);

        Assert.False(r.Ok);
        Assert.Equal("No Visual Studio instance is running.", r.Error);
    }

    [Fact]
    public void A_single_file_reply_from_replaceInFile_is_applied_with_its_changed_lines()
    {
        // The bridge's single-file replaceInFile reply: planned=false with the file and the changed line count, no applied object.
        var reply = """{"ok":true,"result":{"planned":false,"file":"Program.cs","linesChanged":3,"backupPath":"F:\\x\\.aidevhelpers\\backups\\b"}}""";

        var r = IdeEditApplier.Interpret(reply, File);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(3, r.LinesChanged);
    }

    [Fact]
    public void A_failed_write_is_refused()
    {
        var reply = """{"ok":true,"result":{"planned":false,"applied":{"files":[],"skipped":[]},"failed":[{"file":"F:\\x\\Program.cs","error":"locked"}]}}""";

        var r = IdeEditApplier.Interpret(reply, File);

        Assert.False(r.Ok);
    }
}
