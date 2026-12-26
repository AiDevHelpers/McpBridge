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
            var json = await SourceControlTools.PlanGit(repo, "", paths: ["a.txt"], message: "m", sequence: ["stage", "commit"]);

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
            var planned = await SourceControlTools.GitPlan("git", repo, action: "stage", paths: ["a.txt"]);

            using var planDoc = JsonDocument.Parse(planned);
            Assert.True(planDoc.RootElement.GetProperty("ok").GetBoolean(), planned);
            var token = planDoc.RootElement.GetProperty("token").GetString()!;

            var confirmed = await SourceControlTools.GitConfirm(token);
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

    [Fact(Timeout = 60000)]
    public async Task APushWithUncommittedEditsIsPlannedAndNamesThem()
    {
        var repo = NewRepo();
        try
        {
            File.WriteAllText(Path.Combine(repo, "a.txt"), "two");
            foreach (var planned in new[]
            {
                await SourceControlTools.GitPlan("git", repo, action: "push", pushRef: "wip"),
                await SourceControlTools.GitPlan("git", repo, sequence: ["push"], pushRef: "wip"),
            })
            {
                using var doc = JsonDocument.Parse(planned);
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), planned);
                Assert.Equal("a.txt", Assert.Single(doc.RootElement.GetProperty("uncommitted").EnumerateArray()).GetString());
                Assert.Contains("not in this push", doc.RootElement.GetProperty("warning").GetString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            Cleanup(repo);
        }
    }

    [Fact]
    public async Task PlanRefusesAnUnknownTool()
    {
        var json = await SourceControlTools.GitPlan("svn", Path.GetTempPath(), action: "stage");

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task ConfirmRefusesAnUnknownToken()
    {
        var json = await SourceControlTools.GitConfirm("nope");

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
            var delete = await SourceControlTools.GitPlan("git", repo, action: "delete_branch", branch: "feat/x");
            var stage = await SourceControlTools.GitPlan("git", repo, action: "stage", paths: ["a.txt"]);
            var deleteToken = JsonDocument.Parse(delete).RootElement.GetProperty("token").GetString()!;
            var stageToken = JsonDocument.Parse(stage).RootElement.GetProperty("token").GetString()!;

            Assert.True(SourceControlTools.ConfirmNeedsHigh("git_confirm", "{\"token\":\"" + deleteToken + "\"}"));
            Assert.False(SourceControlTools.ConfirmNeedsHigh("git_confirm", "{\"token\":\"" + stageToken + "\"}"));

            // git_confirm is a safe tool, so the gate must still look at it when its token deletes.
            Assert.True(AiDevHelpers.MCP.Core.Services.ApprovalScope.GateLooksAt("git_confirm", "{\"token\":\"" + deleteToken + "\"}"));
            Assert.False(AiDevHelpers.MCP.Core.Services.ApprovalScope.GateLooksAt("git_confirm", "{\"token\":\"" + stageToken + "\"}"));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact(Timeout = 60000)]
    public async Task MergeWithUncommittedChangesIsRefusedAndAskedToCommitFirst()
    {
        var repo = NewRepo();
        try
        {
            File.WriteAllText(Path.Combine(repo, "a.txt"), "two");
            var json = await SourceControlTools.GitPlan("git", repo, action: "merge", branch: "wip");

            using var doc = JsonDocument.Parse(json);
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean(), json);
            Assert.Contains("commit", doc.RootElement.GetProperty("error").GetString()!, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Cleanup(repo);
        }
    }

    [Fact(Timeout = 60000)]
    public async Task SequenceThatCommitsBeforePushIsAllowedOnADirtyTree()
    {
        var repo = NewRepo();
        try
        {
            File.WriteAllText(Path.Combine(repo, "a.txt"), "two");
            var json = await SourceControlTools.GitPlan("git", repo, paths: ["a.txt"], message: "m", sequence: ["stage", "commit", "push"], pushRef: "wip");

            using var doc = JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), json);
        }
        finally
        {
            Cleanup(repo);
        }
    }

    [Fact]
    public void GitPlanAndGitConfirmAreTheEntriesAndPlanAndConfirmAreGone()
    {
        var type = typeof(SourceControlTools);

        Assert.NotNull(type.GetMethod("GitPlan"));
        Assert.NotNull(type.GetMethod("GitConfirm"));
        Assert.Null(type.GetMethod("Plan"));
        Assert.Null(type.GetMethod("Confirm"));
    }

    private static string NewRepo()
    {
        var repo = Path.Combine(Path.GetTempPath(), "gitplan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        RunGit(repo, "init -q");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "one");
        RunGit(repo, "add a.txt");
        RunGit(repo, "-c user.name=t -c user.email=t@t commit -q -m init");
        return repo;
    }

    private static void RunGit(string repo, string args)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", args) { WorkingDirectory = repo, UseShellExecute = false })!;
        process.WaitForExit();
    }

    private static void Cleanup(string repo)
    {
        // git writes read-only object files; clear the flag so the temp repo can be deleted.
        foreach (var file in Directory.EnumerateFiles(repo, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(repo, recursive: true);
    }
}
