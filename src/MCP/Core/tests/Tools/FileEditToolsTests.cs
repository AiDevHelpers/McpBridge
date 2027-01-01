using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class FileEditToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fe-tool-" + Guid.NewGuid().ToString("N"));

    public FileEditToolsTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "sample.txt"), "alpha beta alpha");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private static readonly AiDevHelpers.MCP.Core.Tools.FileEditTools Tools = new(AiDevHelpers.MCP.Core.Tests.Services.TestEdits.Service(AiDevHelpers.MCP.Core.Tests.Services.TestEdits.NoIde()));

    private string Text => File.ReadAllText(Path.Combine(_root, "sample.txt"));

    [Fact(Timeout = 60000)]
    public async Task DryRun_reports_and_changes_nothing()
    {
        using var doc = JsonDocument.Parse(await Tools.FileEdit(
            "apply", filePath: "sample.txt", oldText: "beta", newText: "gamma", dryRun: true, root: _root));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("dryRun").GetBoolean());
        Assert.Equal("alpha beta alpha", Text);
    }

    [Fact(Timeout = 60000)]
    public async Task Apply_then_rollback_round_trips()
    {
        using var edit = JsonDocument.Parse(await Tools.FileEdit(
            "apply", filePath: "sample.txt", oldText: "beta", newText: "gamma", reason: "test", root: _root));
        Assert.True(edit.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("alpha gamma alpha", Text);
        var backup = edit.RootElement.GetProperty("backupPath").GetString();
        Assert.True(File.Exists(backup));

        using var back = JsonDocument.Parse(await Tools.FileEdit(
            "rollback", backupPath: backup, targetFilePath: "sample.txt", reason: "test", root: _root));
        Assert.True(back.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("alpha beta alpha", Text);
    }

    [Fact(Timeout = 60000)]
    public async Task Success_reply_has_exactly_the_documented_fields()
    {
        using var doc = JsonDocument.Parse(await Tools.FileEdit(
            "apply", filePath: "sample.txt", oldText: "beta", newText: "gamma", reason: "test", root: _root));

        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "ok", "filePath", "linesChanged", "backupPath", "dryRun", "description" }, names);
    }

    [Fact(Timeout = 60000)]
    public async Task Failure_reply_has_exactly_ok_and_error()
    {
        using var doc = JsonDocument.Parse(await Tools.FileEdit(
            "apply", filePath: "sample.txt", oldText: "missing", newText: "x", reason: "test", root: _root));

        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "ok", "error" }, names);
    }

    [Fact(Timeout = 60000)]
    public async Task Path_outside_root_is_refused()
    {
        using var doc = JsonDocument.Parse(await Tools.FileEdit(
            "apply", filePath: "../outside.txt", oldText: "a", newText: "b", reason: "test", root: _root));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("error").GetString()));
    }

    [Fact(Timeout = 60000)]
    public async Task Missing_parameter_is_reported()
    {
        using var doc = JsonDocument.Parse(await Tools.FileEdit("apply", filePath: "sample.txt", root: _root));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("required", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact(Timeout = 60000)]
    public async Task Missing_editAction_is_reported_not_thrown()
    {
        // A call without editAction must come back as a JSON error the caller can read, not an unhandled exception.
        using var doc = JsonDocument.Parse(await Tools.FileEdit(editAction: null, filePath: "sample.txt", root: _root));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("editAction", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact(Timeout = 60000)]
    public async Task Without_root_falls_back_to_the_repo_of_the_current_folder()
    {
        // The test host runs inside the repo, so a root is found; the edit then fails on a missing file, not on the root.
        using var doc = JsonDocument.Parse(await Tools.FileEdit(
            "apply", filePath: "definitely-not-here-" + Guid.NewGuid().ToString("N") + ".txt", oldText: "a", newText: "b"));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("error").GetString()));
    }
}
