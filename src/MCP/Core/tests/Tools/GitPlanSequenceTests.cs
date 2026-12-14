using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class GitPlanSequenceTests
{
    [Fact(Timeout = 60000)]
    public async Task SequenceWithoutAction_IsPlanned()
    {
        var repo = Path.Combine(Path.GetTempPath(), "gitplan-seq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        try
        {
            File.WriteAllText(Path.Combine(repo, "a.txt"), "one");
            var json = await SourceControlTools.GitPlan(repo, "", paths: ["a.txt"], message: "m", sequence: ["stage", "commit"]);

            using var doc = JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), json);
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact(Timeout = 60000)]
    public async Task PlanRoutesAGitWriteAndConfirmRunsIt()
    {
        var repo = Path.Combine(Path.GetTempPath(), "plan-git-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", "init -q") { WorkingDirectory = repo, UseShellExecute = false })!.WaitForExit();
        try
        {
            File.WriteAllText(Path.Combine(repo, "a.txt"), "one");
            var planned = await SourceControlTools.Plan("git", repo, action: "stage", paths: ["a.txt"]);

            using var planDoc = JsonDocument.Parse(planned);
            Assert.True(planDoc.RootElement.GetProperty("ok").GetBoolean(), planned);
            var token = planDoc.RootElement.GetProperty("token").GetString()!;

            var confirmed = await SourceControlTools.Confirm(token);
            using var confirmDoc = JsonDocument.Parse(confirmed);
            Assert.True(confirmDoc.RootElement.GetProperty("ok").GetBoolean(), confirmed);
        }
        finally
        {
            // git writes read-only object files; clear the flag so the temp repo can be deleted.
            foreach (var file in Directory.EnumerateFiles(repo, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public async Task PlanRefusesAnUnknownTool()
    {
        var json = await SourceControlTools.Plan("svn", Path.GetTempPath(), action: "stage");

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task ConfirmRefusesAnUnknownToken()
    {
        var json = await SourceControlTools.Confirm("nope");

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task ConfirmOfADeleteAsksAtHighAndAStageDoesNot()
    {
        var repo = Path.Combine(Path.GetTempPath(), "plan-level-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        try
        {
            File.WriteAllText(Path.Combine(repo, "a.txt"), "one");
            var delete = await SourceControlTools.Plan("git", repo, action: "delete_branch", branch: "feat/x");
            var stage = await SourceControlTools.Plan("git", repo, action: "stage", paths: ["a.txt"]);
            var deleteToken = JsonDocument.Parse(delete).RootElement.GetProperty("token").GetString()!;
            var stageToken = JsonDocument.Parse(stage).RootElement.GetProperty("token").GetString()!;

            Assert.True(SourceControlTools.ConfirmNeedsHigh("confirm", "{\"token\":\"" + deleteToken + "\"}"));
            Assert.False(SourceControlTools.ConfirmNeedsHigh("confirm", "{\"token\":\"" + stageToken + "\"}"));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }
}
