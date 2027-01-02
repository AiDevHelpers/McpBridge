using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>file_read replies fit the caller's budget without breaking JSON, and the prompt names the file acted on.</summary>
public sealed class FileReadReplyFitTests
{
    private static string Reply(int lineCount, int textLength)
    {
        var lines = Enumerable.Range(1, lineCount).Select(n => new { n, text = new string('x', textLength) });
        return JsonSerializer.Serialize(new { ok = true, path = "p", lineCount, lines, truncated = false, nextLine = (int?)null });
    }

    [Fact]
    public void A_long_reply_is_cut_to_whole_lines_and_stays_valid_json()
    {
        var reply = Reply(500, 40);

        var fitted = FileReadReplyFit.Fit(reply, 400);

        var doc = JsonDocument.Parse(fitted).RootElement;
        var kept = doc.GetProperty("lines").GetArrayLength();
        Assert.True(kept > 0 && kept < 500);
        Assert.True(doc.GetProperty("truncated").GetBoolean());
        Assert.Equal(kept + 1, doc.GetProperty("nextLine").GetInt32());
        Assert.Equal(500, doc.GetProperty("lineCount").GetInt32());
        Assert.True(AiDevHelpers.AgentHelpers.Core.Services.TokenEstimator.FitsInBudget(fitted, 400));
    }

    [Fact]
    public void A_reply_that_fits_is_unchanged()
    {
        var reply = Reply(2, 5);

        Assert.Equal(reply, FileReadReplyFit.Fit(reply, 10_000));
    }

    [Fact]
    public void A_single_huge_line_is_cut_and_marked_line_truncated()
    {
        var reply = Reply(1, 20_000);

        var fitted = FileReadReplyFit.Fit(reply, 300);

        var doc = JsonDocument.Parse(fitted).RootElement;
        var line = doc.GetProperty("lines")[0];
        Assert.True(line.GetProperty("lineTruncated").GetBoolean());
        Assert.True(line.GetProperty("text").GetString()!.Length < 20_000);
        Assert.True(AiDevHelpers.AgentHelpers.Core.Services.TokenEstimator.FitsInBudget(fitted, 300));
    }

    [Fact]
    public void An_error_reply_is_left_alone()
    {
        var error = JsonSerializer.Serialize(new { ok = false, error = new string('e', 50_000) });

        Assert.Equal(error, FileReadReplyFit.Fit(error, 100));
    }

    [Fact]
    public void The_prompt_target_is_the_file_acted_on_and_not_the_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "target-root");
        var args = JsonSerializer.Serialize(new { root, filePath = "src/a.txt" });

        var target = ApprovalScope.TargetPathOf(args);

        Assert.Equal(Path.GetFullPath(Path.Combine(root, "src", "a.txt")), target);
    }

    [Fact]
    public void A_rollback_backup_outside_our_roots_asks()
    {
        var root = Path.Combine(Path.GetTempPath(), "bk-root");
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere-backups", "b.bak");

        Assert.True(ApprovalScope.GateAsks("file_edit", JsonSerializer.Serialize(new { root, backupPath = outside }), [root], [], false));
    }
}
