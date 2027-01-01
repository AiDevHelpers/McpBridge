using System.Diagnostics;
using AiDevHelpers.Common.Processes;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>
/// Real git: a superproject with one submodule, each with a bare origin. Covers pin, commit, push, merge and the refusals
/// that keep the submodules on the superproject's branch.
/// </summary>
public sealed class SubmoduleSyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sync-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private sealed record Repos(string Super, string SuperOrigin, string Sub, string SubOrigin);

    private static string Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["GIT_AUTHOR_NAME"] = "test";
        psi.Environment["GIT_AUTHOR_EMAIL"] = "test@example.com";
        psi.Environment["GIT_COMMITTER_NAME"] = "test";
        psi.Environment["GIT_COMMITTER_EMAIL"] = "test@example.com";
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var output = stdout.Result.Trim();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr.Result}{output}");
        }

        return output;
    }

    private static string Url(string path) => Path.GetFullPath(path).Replace('\\', '/');

    /// <summary>A superproject on main with submodule external/Sub on main, detached, and both origins holding main.</summary>
    private Repos Setup()
    {
        Directory.CreateDirectory(_root);
        var subOrigin = Path.Combine(_root, "sub.git");
        var superOrigin = Path.Combine(_root, "super.git");
        var sub = Path.Combine(_root, "sub");
        var super = Path.Combine(_root, "super");

        Git(_root, "init", "--bare", "-b", "main", subOrigin);
        Git(_root, "init", "--bare", "-b", "main", superOrigin);

        Git(_root, "init", "-b", "main", sub);
        File.WriteAllText(Path.Combine(sub, "a.txt"), "one");
        Git(sub, "add", "a.txt");
        Git(sub, "commit", "-m", "sub base");
        Git(sub, "remote", "add", "origin", Url(subOrigin));
        Git(sub, "push", "-u", "origin", "main");

        Git(_root, "init", "-b", "main", super);
        File.WriteAllText(Path.Combine(super, "root.txt"), "root");
        Git(super, "add", "root.txt");
        Git(super, "-c", "protocol.file.allow=always", "submodule", "add", Url(subOrigin), "external/Sub");
        Git(super, "commit", "-m", "super base");
        Git(super, "remote", "add", "origin", Url(superOrigin));
        Git(super, "push", "-u", "origin", "main");
        Git(super, "submodule", "update", "--init", "--recursive");

        // The code under test commits and merges inside these repos, so give each one a local identity: CI runners have none.
        foreach (var repo in new[] { sub, super, Path.Combine(super, "external", "Sub") })
        {
            Git(repo, "config", "user.name", "test");
            Git(repo, "config", "user.email", "test@example.com");
        }

        return new Repos(super, superOrigin, Path.Combine(super, "external", "Sub"), subOrigin);
    }

    private static async Task<GitResult> ConfirmOk(SourceControlService service, string token)
    {
        var result = await service.ConfirmAsync(token);
        Assert.True(result.Ok, result.Output);
        return result;
    }

    [Fact]
    public async Task Single_submodule_commit_also_records_the_superproject_pointer()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/pointer");
        Git(repos.Sub, "checkout", "-b", "feat/pointer");
        var service = new SourceControlService(new ProcessGitRunner());

        File.WriteAllText(Path.Combine(repos.Sub, "a.txt"), "two");
        await ConfirmOk(service, (await service.PlanAsync(repos.Sub, "stage", ["a.txt"])).Token);
        await ConfirmOk(service, (await service.PlanAsync(repos.Sub, "commit", message: "sub change")).Token);

        Assert.Equal(Git(repos.Sub, "rev-parse", "HEAD"), Git(repos.Super, "rev-parse", "HEAD:external/Sub"));
        Assert.Equal("", Git(repos.Super, "status", "--porcelain"));
    }

    [Fact]
    public async Task Pin_commit_and_push_move_the_submodule_and_the_superproject_together()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/sync");
        var service = new SourceControlService(new ProcessGitRunner());

        await ConfirmOk(service, (await service.PlanSyncPinAsync(repos.Super, null)).Token);
        Assert.Equal("feat/sync", Git(repos.Sub, "rev-parse", "--abbrev-ref", "HEAD"));

        File.WriteAllText(Path.Combine(repos.Sub, "a.txt"), "two");
        await ConfirmOk(service, (await service.PlanSyncCommitAsync(repos.Super, "sync change")).Token);

        var subHead = Git(repos.Sub, "rev-parse", "HEAD");
        Assert.Equal(subHead, Git(repos.Super, "rev-parse", "HEAD:external/Sub"));
        Assert.Equal("sync change", Git(repos.Super, "log", "-1", "--format=%s"));
        Assert.Equal("", Git(repos.Super, "status", "--porcelain"));

        await ConfirmOk(service, (await service.PlanSyncPushAsync(repos.Super, null)).Token);
        Assert.Equal(subHead, Git(repos.SubOrigin, "rev-parse", "refs/heads/feat/sync"));
        Assert.Equal(Git(repos.Super, "rev-parse", "HEAD"), Git(repos.SuperOrigin, "rev-parse", "refs/heads/feat/sync"));
    }

    [Fact]
    public async Task Commit_refuses_a_submodule_that_is_not_on_the_superproject_branch()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/sync");
        var service = new SourceControlService(new ProcessGitRunner());
        File.WriteAllText(Path.Combine(repos.Sub, "a.txt"), "two");

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.PlanSyncCommitAsync(repos.Super, "nope"));

        Assert.Contains("must be on branch feat/sync", error.Message);
    }

    [Fact]
    public async Task Merge_merges_every_submodule_and_the_pointer_commit_keeps_them_in_sync()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/sync");
        var service = new SourceControlService(new ProcessGitRunner());
        await ConfirmOk(service, (await service.PlanSyncPinAsync(repos.Super, null)).Token);

        Git(repos.Sub, "checkout", "-b", "feat/other");
        File.WriteAllText(Path.Combine(repos.Sub, "b.txt"), "other");
        Git(repos.Sub, "add", "b.txt");
        Git(repos.Sub, "commit", "-m", "sub other");
        Git(repos.Sub, "checkout", "feat/sync");

        Git(repos.Super, "checkout", "-b", "feat/other", "main");
        File.WriteAllText(Path.Combine(repos.Super, "other.txt"), "other");
        Git(repos.Super, "add", "other.txt");
        Git(repos.Super, "commit", "-m", "root other");
        Git(repos.Super, "checkout", "feat/sync");

        await ConfirmOk(service, (await service.PlanSyncMergeAsync(repos.Super, "feat/other")).Token);
        Assert.Equal(2, Git(repos.Sub, "rev-list", "--parents", "-n1", "HEAD").Split(' ').Length - 1);

        await ConfirmOk(service, (await service.PlanSyncCommitAsync(repos.Super, "sync after merge")).Token);
        Assert.Equal(Git(repos.Sub, "rev-parse", "HEAD"), Git(repos.Super, "rev-parse", "HEAD:external/Sub"));
    }

    /// <summary>feat/other records a submodule commit that lives on a submodule branch with another name. Leaves feat/sync checked out.</summary>
    private static async Task<string> RecordOnAnotherSubBranch(Repos repos, SourceControlService service)
    {
        Git(repos.Super, "checkout", "-b", "feat/sync");
        await ConfirmOk(service, (await service.PlanSyncPinAsync(repos.Super, null)).Token);

        Git(repos.Sub, "checkout", "-b", "chore/x");
        File.WriteAllText(Path.Combine(repos.Sub, "b.txt"), "other");
        Git(repos.Sub, "add", "b.txt");
        Git(repos.Sub, "commit", "-m", "sub other");
        var recorded = Git(repos.Sub, "rev-parse", "HEAD");

        Git(repos.Super, "checkout", "-b", "feat/other");
        Git(repos.Super, "add", "external/Sub");
        Git(repos.Super, "commit", "-m", "move the pointer");
        Git(repos.Super, "checkout", "feat/sync");
        Git(repos.Sub, "checkout", "feat/sync");
        return recorded;
    }

    [Fact]
    public async Task Merge_moves_the_submodule_to_the_commit_the_merged_branch_records()
    {
        var repos = Setup();
        var service = new SourceControlService(new ProcessGitRunner());
        var recorded = await RecordOnAnotherSubBranch(repos, service);

        var plan = await service.PlanSyncMergeAsync(repos.Super, "feat/other");
        Assert.False(service.IsDestructive(plan.Token));
        await ConfirmOk(service, plan.Token);

        Assert.Equal(recorded, Git(repos.Sub, "rev-parse", "HEAD"));
        Assert.Equal("feat/sync", Git(repos.Sub, "rev-parse", "--abbrev-ref", "HEAD"));
        Assert.Equal("", Git(repos.Super, "status", "--porcelain"));
    }

    [Fact]
    public async Task Merge_leaves_an_uninitialized_submodule_initialized_at_the_recorded_commit()
    {
        var repos = Setup();
        var service = new SourceControlService(new ProcessGitRunner());
        var recorded = await RecordOnAnotherSubBranch(repos, service);
        Git(repos.Super, "submodule", "deinit", "-f", "--all");

        await ConfirmOk(service, (await service.PlanSyncMergeAsync(repos.Super, "feat/other")).Token);

        var status = Git(repos.Super, "submodule", "status", "--", "external/Sub");
        Assert.DoesNotContain(status[..1], "-+U");
        Assert.Contains(recorded, status);
        Assert.Equal("", Git(repos.Super, "status", "--porcelain"));
    }

    [Fact]
    public async Task Merge_merges_the_recorded_commit_into_a_submodule_that_has_diverged()
    {
        var repos = Setup();
        var service = new SourceControlService(new ProcessGitRunner());
        var recorded = await RecordOnAnotherSubBranch(repos, service);
        Git(repos.Sub, "commit", "--allow-empty", "-m", "own work");
        var own = Git(repos.Sub, "rev-parse", "HEAD");
        Git(repos.Super, "add", "external/Sub");
        Git(repos.Super, "commit", "-m", "own pointer");

        // The superproject pointers conflict; the submodule merge still has to bring in the recorded commit.
        _ = await service.ConfirmAsync((await service.PlanSyncMergeAsync(repos.Super, "feat/other")).Token);

        _ = Git(repos.Sub, "merge-base", "--is-ancestor", recorded, "HEAD");
        _ = Git(repos.Sub, "merge-base", "--is-ancestor", own, "HEAD");
    }

    [Fact]
    public async Task Merge_refuses_when_the_submodule_does_not_have_the_recorded_commit()
    {
        var repos = Setup();
        var service = new SourceControlService(new ProcessGitRunner());
        _ = await RecordOnAnotherSubBranch(repos, service);
        Git(repos.Super, "checkout", "feat/other");
        Git(repos.Super, "update-index", "--cacheinfo", "160000," + new string('1', 40) + ",external/Sub");
        Git(repos.Super, "commit", "-m", "pointer to a commit nobody has here");
        Git(repos.Super, "checkout", "feat/sync");

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.PlanSyncMergeAsync(repos.Super, "feat/other"));

        Assert.Contains("external/Sub", error.Message);
        Assert.Contains("Fetch", error.Message);
    }

    [Fact]
    public async Task A_merge_refused_for_uncommitted_changes_names_them()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/sync");
        Git(repos.Super, "checkout", "main");
        File.WriteAllText(Path.Combine(repos.Super, "root.txt"), "main change");
        Git(repos.Super, "commit", "-am", "main change");
        Git(repos.Super, "checkout", "feat/sync");
        File.WriteAllText(Path.Combine(repos.Super, "root.txt"), "changed");
        var service = new SourceControlService(new ProcessGitRunner());

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(repos.Super, "merge", branch: "main"));

        Assert.Contains("root.txt", error.Message);
    }

    [Fact]
    public async Task Merge_does_not_branch_a_submodule_whose_pointer_is_unchanged()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/sync");
        Git(repos.Super, "checkout", "-b", "feat/other", "main");
        Git(repos.Super, "checkout", "feat/sync");
        var service = new SourceControlService(new ProcessGitRunner());
        await ConfirmOk(service, (await service.PlanSyncPinAsync(repos.Super, null)).Token);

        var plan = await service.PlanSyncMergeAsync(repos.Super, "feat/other");

        Assert.DoesNotContain(plan.Steps, s => s.Action == "create_branch");
        await ConfirmOk(service, plan.Token);
        Assert.Throws<InvalidOperationException>(() => Git(repos.Sub, "rev-parse", "--verify", "-q", "refs/heads/feat/other"));
        Assert.Equal("feat/sync", Git(repos.Sub, "rev-parse", "--abbrev-ref", "HEAD"));
    }

    [Fact]
    public async Task Merge_refuses_a_submodule_whose_base_branch_is_at_another_commit()
    {
        var repos = Setup();
        Git(repos.Super, "checkout", "-b", "feat/sync");
        Git(repos.Super, "checkout", "-b", "feat/other", "main");
        Git(repos.Super, "checkout", "feat/sync");
        var service = new SourceControlService(new ProcessGitRunner());
        await ConfirmOk(service, (await service.PlanSyncPinAsync(repos.Super, null)).Token);
        var pinned = Git(repos.Sub, "rev-parse", "HEAD");
        Git(repos.Sub, "commit", "--allow-empty", "-m", "moves feat/sync past the pin");
        Git(repos.Sub, "checkout", "--detach", pinned);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.PlanSyncMergeAsync(repos.Super, "feat/other"));

        Assert.Contains("feat/sync", error.Message);
    }
}
