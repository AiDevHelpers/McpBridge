using System.Diagnostics;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>safe_switch closes the IDE, saves changes to the main checkout's branch, switches, and keeps that branch in the target.</summary>
public sealed class SafeSwitchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "safeswitch-" + Guid.NewGuid().ToString("N"));
    private readonly string _main;
    private readonly string _wt;
    private readonly FakeIde _ide = new();

    public SafeSwitchTests()
    {
        Directory.CreateDirectory(_root);
        _main = Path.Combine(_root, "main");
        _wt = Path.Combine(_root, "wt");

        // The main checkout is deliberately not on "wip": the branch is read, never assumed.
        Git(_root, "init", "-b", "trunk", _main);
        Git(_main, "config", "user.name", "t");
        Git(_main, "config", "user.email", "t@example.test");
        Commit(_main, "base.txt", "base");
        Git(_main, "branch", "target");
        Git(_main, "worktree", "add", "-b", "feature", _wt);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeIde : IIdeCloser
    {
        public string? Error { get; set; }

        public List<string> Calls { get; } = [];

        public Task<IdeClosed> CloseAsync(string folder, CancellationToken ct)
        {
            Calls.Add("close");
            return Task.FromResult(new IdeClosed(Error, _ =>
            {
                Calls.Add("reopen");
                return Task.FromResult<string?>(null);
            }));
        }
    }

    private SourceControlService Service() => new(new ProcessGitRunner(), ide: _ide);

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
        return process.ExitCode == 0 ? output.Trim() : throw new InvalidOperationException(error);
    }

    private static void Commit(string repo, string file, string text)
    {
        File.WriteAllText(Path.Combine(repo, file), text);
        Git(repo, "add", "-A");
        Git(repo, "commit", "-m", file);
    }

    [Fact]
    public async Task ChangedFilesAreCommittedAndReachTheMainCheckoutAndTheTarget()
    {
        File.WriteAllText(Path.Combine(_wt, "new.txt"), "n");
        var service = Service();
        var plan = await service.PlanSafeSwitchAsync(_wt, "target");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        Assert.Equal("target", Git(_wt, "rev-parse", "--abbrev-ref", "HEAD"));
        Assert.True(File.Exists(Path.Combine(_main, "new.txt")));
        Assert.True(File.Exists(Path.Combine(_wt, "new.txt")));
        Assert.Contains("target", Git(_wt, "log", "-1", "--format=%s", "feature"), StringComparison.Ordinal);
        Assert.Equal(["close", "reopen"], _ide.Calls);
    }

    [Fact]
    public async Task ATargetThatIsOnlyBehindIsFastForwarded()
    {
        Git(_main, "switch", "-c", "other", "trunk");
        Git(_main, "switch", "trunk");
        Commit(_main, "later.txt", "l");
        var service = Service();
        var plan = await service.PlanSafeSwitchAsync(_wt, "target");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.True(result.Ok, result.Output);
        Assert.Equal(Git(_main, "rev-parse", "trunk"), Git(_wt, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task AConflictWithTheMainCheckoutStopsBeforeTheSwitch()
    {
        Commit(_main, "same.txt", "main");
        File.WriteAllText(Path.Combine(_wt, "same.txt"), "feature");
        var service = Service();
        var plan = await service.PlanSafeSwitchAsync(_wt, "target");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.False(result.Ok);
        Assert.Contains("same.txt", result.Output, StringComparison.Ordinal);
        Assert.Equal("feature", Git(_wt, "rev-parse", "--abbrev-ref", "HEAD"));
        Assert.Equal(string.Empty, Git(_main, "status", "--porcelain"));
        Assert.Equal(["close", "reopen"], _ide.Calls);
    }

    [Fact]
    public async Task AnIdeThatWillNotCloseStopsEverything()
    {
        _ide.Error = "unsaved";
        File.WriteAllText(Path.Combine(_wt, "new.txt"), "n");
        var service = Service();
        var plan = await service.PlanSafeSwitchAsync(_wt, "target");

        var result = await service.ConfirmAsync(plan.Token);

        Assert.False(result.Ok);
        Assert.Equal("feature", Git(_wt, "rev-parse", "--abbrev-ref", "HEAD"));
        Assert.NotEqual(string.Empty, Git(_wt, "status", "--porcelain"));
    }

    [Fact]
    public async Task ATargetCheckedOutElsewhereIsRefusedAtPlan() =>
        await Assert.ThrowsAsync<ArgumentException>(() => Service().PlanSafeSwitchAsync(_wt, "trunk"));
}
