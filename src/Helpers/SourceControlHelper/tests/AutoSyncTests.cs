using System.Diagnostics;
using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A push or merge on a branch that is behind origin merges origin's branch first; a conflict is aborted and nothing is pushed.</summary>
public sealed class AutoSyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "autosync-" + Guid.NewGuid().ToString("N"));
    private readonly string _origin;
    private readonly string _mine;
    private readonly string _theirs;

    public AutoSyncTests()
    {
        Directory.CreateDirectory(_root);
        _origin = Path.Combine(_root, "origin.git");
        _mine = Path.Combine(_root, "mine");
        _theirs = Path.Combine(_root, "theirs");
        Git(_root, "init", "--bare", "-b", "work", _origin);
        Git(_root, "clone", _origin, _theirs);
        Identify(_theirs);
        Commit(_theirs, "base.txt", "base");
        Git(_theirs, "push", "-u", "origin", "HEAD:work");
        Git(_root, "clone", _origin, _mine);
        Identify(_mine);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private static SourceControlService Service() => new(new ProcessGitRunner());

    private static void Identify(string repo)
    {
        Git(repo, "config", "user.name", "t");
        Git(repo, "config", "user.email", "t@example.test");
    }

    private static string Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? output : throw new InvalidOperationException(error);
    }

    private static void Commit(string repo, string file, string text)
    {
        File.WriteAllText(Path.Combine(repo, file), text);
        Git(repo, "add", "-A");
        Git(repo, "commit", "-m", file);
    }

    private void TheyPush(string file, string text)
    {
        Commit(_theirs, file, text);
        Git(_theirs, "push", "origin", "HEAD:work");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APushOfABranchThatIsBehindMergesFirst(bool synced)
    {
        TheyPush("theirs.txt", "x");
        Commit(_mine, "mine.txt", "y");
        var service = Service();

        string token;
        string description;
        if (synced)
        {
            var plan = await service.PlanSyncPushAsync(_mine, null);
            (token, description) = (plan.Token, plan.Description);
        }
        else
        {
            var plan = await service.PlanAsync(_mine, "push");
            (token, description) = (plan.Token, plan.Description);
        }

        Assert.Contains("merge", description, StringComparison.Ordinal);
        var result = await service.ConfirmAsync(token);

        Assert.True(result.Ok, result.Output);
        var onOrigin = Git(_origin, "ls-tree", "--name-only", "work");
        Assert.Contains("mine.txt", onOrigin, StringComparison.Ordinal);
        Assert.Contains("theirs.txt", onOrigin, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConflictIsAbortedAndNothingIsPushed()
    {
        TheyPush("same.txt", "theirs");
        Commit(_mine, "same.txt", "mine");
        var before = Git(_origin, "rev-parse", "work");
        var service = Service();
        var plan = await service.PlanAsync(_mine, "push");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.False(result.Ok);
        Assert.Contains("same.txt", result.Output, StringComparison.Ordinal);
        Assert.Equal(before, Git(_origin, "rev-parse", "work"));
        Assert.False(File.Exists(Path.Combine(_mine, ".git", "MERGE_HEAD")));
    }

    [Fact]
    public async Task AMergeIntoABranchThatIsBehindBringsItUpToDateFirst()
    {
        TheyPush("theirs.txt", "x");
        Git(_mine, "switch", "-c", "feature");
        Commit(_mine, "feature.txt", "f");
        Git(_mine, "switch", "work");
        var service = Service();
        var plan = await service.PlanAsync(_mine, "merge", branch: "feature");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        Assert.True(File.Exists(Path.Combine(_mine, "theirs.txt")));
        Assert.True(File.Exists(Path.Combine(_mine, "feature.txt")));
    }

    [Fact]
    public async Task AMergeIntoABranchThatIsOnlyBehindFastForwardsFirst()
    {
        TheyPush("theirs.txt", "x");
        Git(_mine, "switch", "-c", "feature");
        Commit(_mine, "feature.txt", "f");
        Git(_mine, "switch", "work");
        var service = Service();
        var plan = await service.PlanAsync(_mine, "merge", branch: "feature");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        Assert.Equal("1", Git(_mine, "rev-list", "--count", "--merges", "HEAD").Trim());
    }

    [Fact]
    public async Task ASyncPushSkipsARepoThatIsOnlyBehind()
    {
        var subOrigin = Path.Combine(_root, "sub.git");
        var seed = Path.Combine(_root, "subseed");
        Git(_root, "init", "--bare", "-b", "work", subOrigin);
        Git(_root, "clone", subOrigin, seed);
        Identify(seed);
        Commit(seed, "s.txt", "s");
        Git(seed, "push", "origin", "HEAD:work");
        Git(_mine, "-c", "protocol.file.allow=always", "submodule", "add", "-b", "work", subOrigin, "sub");
        Git(_mine, "commit", "-m", "add sub");
        Identify(Path.Combine(_mine, "sub"));
        Commit(seed, "newer.txt", "n");
        Git(seed, "push", "origin", "HEAD:work");
        var service = Service();
        var plan = await service.PlanSyncPushAsync(_mine, null);

        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        Assert.DoesNotContain("merge", plan.Description, StringComparison.Ordinal);
        Assert.Equal(Git(seed, "rev-parse", "HEAD"), Git(subOrigin, "rev-parse", "work"));
    }

    [Fact]
    public async Task ACommitAndPushOnABehindBranchMergesAfterTheCommit()
    {
        TheyPush("theirs.txt", "x");
        File.WriteAllText(Path.Combine(_mine, "mine.txt"), "y");
        var service = Service();
        var plan = await service.PlanSequenceAsync(_mine, ["stage", "commit", "push"], paths: ["mine.txt"], message: "m");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        Assert.Contains("mine.txt", Git(_origin, "ls-tree", "--name-only", "work"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABranchThatIsUpToDateIsPushedAsBefore()
    {
        Commit(_mine, "mine.txt", "y");

        var plan = await Service().PlanAsync(_mine, "push");

        Assert.DoesNotContain("merge", plan.Description, StringComparison.Ordinal);
    }
}
