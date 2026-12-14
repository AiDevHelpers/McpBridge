using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.SourceControlHelper;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

public sealed class GitHubServiceTests
{
    private const string ChecksJson =
        "[{\"name\":\"build-and-test\",\"state\":\"FAILURE\",\"bucket\":\"fail\",\"link\":\"https://github.com/o/r/actions/runs/123/job/456\",\"workflow\":\"CI\"}," +
        "{\"name\":\"vscode-extension\",\"state\":\"SUCCESS\",\"bucket\":\"pass\",\"link\":\"https://github.com/o/r/actions/runs/123/job/457\",\"workflow\":\"CI\"}]";

    private sealed class FakeGh(Func<IReadOnlyList<string>, GitResult> handler) : IGhRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(" ", arguments));
            return Task.FromResult(handler(arguments));
        }
    }

    [Fact]
    public async Task ChecksParsesEachJob()
    {
        var gh = new FakeGh(_ => new GitResult(true, 0, ChecksJson));

        var result = await new GitHubService(gh).ChecksAsync("repo", 7);

        Assert.Null(result.Error);
        Assert.Equal(2, result.Checks.Count);
        Assert.Equal(new CheckStatus("build-and-test", "FAILURE", "fail", "https://github.com/o/r/actions/runs/123/job/456"), result.Checks[0]);
        Assert.Equal("pr checks 7 --json name,state,bucket,link", Assert.Single(gh.Calls));
    }

    [Fact]
    public async Task ChecksStillParsesWhenGhExitsNonZeroForFailingOrPendingChecks()
    {
        var gh = new FakeGh(_ => new GitResult(false, 8, ChecksJson));

        var result = await new GitHubService(gh).ChecksAsync("repo", 7);

        Assert.Null(result.Error);
        Assert.Equal(2, result.Checks.Count);
    }

    [Fact]
    public async Task ChecksReportsGhOutputWhenThereIsNoJson()
    {
        var gh = new FakeGh(_ => new GitResult(false, 1, "no pull requests found"));

        var result = await new GitHubService(gh).ChecksAsync("repo", 7);

        Assert.Empty(result.Checks);
        Assert.Equal("no pull requests found", result.Error);
    }

    [Fact]
    public async Task CiFailureReadsTheFailedLogOfTheFailingRun()
    {
        var log = "build\tStep\tline one\nbuild\tStep\terror CS1002: ; expected\nbuild\tStep\tline three\nbuild\tStep\t##[error]Process completed with exit code 1.";
        var gh = new FakeGh(args => args[0] == "pr" ? new GitResult(false, 1, ChecksJson) : new GitResult(true, 0, log));

        var failure = await new GitHubService(gh).CiFailureAsync("repo", 7);

        Assert.Null(failure.Error);
        Assert.Equal("build-and-test", failure.Job);
        Assert.Equal("123", failure.RunId);
        Assert.Equal(["build\tStep\terror CS1002: ; expected", "build\tStep\t##[error]Process completed with exit code 1."], failure.Lines);
        Assert.Equal("run view 123 --log-failed", gh.Calls[1]);
    }

    [Fact]
    public async Task CiFailureFallsBackToTheEndOfTheLogWhenNoLineLooksLikeAnError()
    {
        var log = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"line {i}"));
        var gh = new FakeGh(args => args[0] == "pr" ? new GitResult(false, 1, ChecksJson) : new GitResult(true, 0, log));

        var failure = await new GitHubService(gh).CiFailureAsync("repo", 7, maxLines: 3);

        Assert.Equal(["line 8", "line 9", "line 10"], failure.Lines);
    }

    [Fact]
    public async Task CiFailureCapsTheErrorLines()
    {
        var log = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"error E{i}"));
        var gh = new FakeGh(args => args[0] == "pr" ? new GitResult(false, 1, ChecksJson) : new GitResult(true, 0, log));

        var failure = await new GitHubService(gh).CiFailureAsync("repo", 7, maxLines: 4);

        Assert.Equal(4, failure.Lines.Count);
        Assert.Equal("error E1", failure.Lines[0]);
    }

    [Fact]
    public async Task CiFailureSaysSoWhenNothingFailed()
    {
        var passing = "[{\"name\":\"a\",\"state\":\"SUCCESS\",\"bucket\":\"pass\",\"link\":\"https://github.com/o/r/actions/runs/9/job/1\"}]";
        var gh = new FakeGh(_ => new GitResult(true, 0, passing));

        var failure = await new GitHubService(gh).CiFailureAsync("repo", 7);

        Assert.Null(failure.Job);
        Assert.False(string.IsNullOrWhiteSpace(failure.Error));
        Assert.Single(gh.Calls);
    }

    [Fact]
    public async Task CiFailureReportsAFailingJobWithoutARunLink()
    {
        var odd = "[{\"name\":\"external\",\"state\":\"FAILURE\",\"bucket\":\"fail\",\"link\":\"https://example.com/status\"}]";
        var gh = new FakeGh(_ => new GitResult(false, 1, odd));

        var failure = await new GitHubService(gh).CiFailureAsync("repo", 7);

        Assert.Equal("external", failure.Job);
        Assert.Null(failure.RunId);
        Assert.False(string.IsNullOrWhiteSpace(failure.Error));
    }

    [Fact]
    public void RequestIsNonInteractiveAndBounded()
    {
        var request = ProcessGhRunner.BuildRequest("repo", ["pr", "list"]);

        Assert.Equal("gh", request.FileName);
        Assert.Equal(["pr", "list"], request.Arguments);
        Assert.Equal("repo", request.WorkingDirectory);
        Assert.Equal(TimeSpan.FromMinutes(2), request.Timeout);
        Assert.Equal(TimeSpan.FromMinutes(1), request.NoOutputTimeout);
        Assert.Equal(2_000_000, request.MaxOutputChars);
        Assert.Equal("1", request.Environment!["GH_PROMPT_DISABLED"]);
        Assert.Equal("1", request.Environment["GH_NO_UPDATE_NOTIFIER"]);
        Assert.Equal("1", request.Environment["GH_NO_EXTENSION_UPDATE_NOTIFIER"]);
        Assert.Equal("1", request.Environment["NO_COLOR"]);
        Assert.Equal("cat", request.Environment["GH_PAGER"]);
    }

    [Fact]
    public void JsonStaysReadableWhenGhAlsoWritesAWarning()
    {
        var raw = new CommandResult { ExitCode = 0, StdOut = ChecksJson, StdErr = "A new gh version is available\n" };

        var result = ProcessGhRunner.ToResult(raw);

        Assert.True(result.Ok);
        Assert.Equal(ChecksJson, result.Stdout);
        Assert.Equal("A new gh version is available\n", result.Stderr);
    }

    [Fact]
    public void MissingGhIsAFailedResultNotAnException()
    {
        var result = ProcessGhRunner.ToResult(new CommandResult { Launched = false, LaunchError = "gh did not start." });

        Assert.False(result.Ok);
        Assert.Equal(-1, result.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(result.Output));
    }

    [Fact]
    public void TimedOutGhIsAFailedResultWithItsPartialOutput()
    {
        var result = ProcessGhRunner.ToResult(new CommandResult { TimedOut = true, ExitCode = -1, StdOut = "partial" });

        Assert.False(result.Ok);
        Assert.Contains("partial", result.Output);
    }

    private const string PrFields = "number,title,state,baseRefName,headRefName,headRefOid,isDraft,mergeable,reviewDecision,url,body";

    // Every read request the catalog must build. The verb, banned-flag and @-file tests run over this list.
    private static readonly GhReadRequest[] ReadRequests =
    [
        new("pr", "view", Number: 7),
        new("pr", "list"),
        new("pr", "checks", Number: 7),
        new("pr", "diff", Number: 7),
        new("issue", "view", Number: 3),
        new("issue", "list"),
        new("run", "view", Number: 123),
        new("run", "view_log_failed", Number: 123),
        new("run", "list"),
        new("workflow", "list"),
        new("workflow", "view", Target: "ci.yml"),
        new("release", "list"),
        new("release", "view", Target: "v1.2.3"),
        new("repo", "view"),
        new("label", "list"),
        new("search", "repos", Query: "-label:bug", Limit: 5),
        new("search", "issues", Query: "crash", Limit: 5),
        new("search", "prs", Query: "-draft:true", Limit: 5),
    ];

    [Fact]
    public void PrViewBuildsExactArguments()
    {
        var args = GhCatalog.BuildRead(new GhReadRequest("pr", "view", Number: 7));

        Assert.Equal(["pr", "view", "7", "--json", PrFields], args);
    }

    [Fact]
    public void RunLogFailedUsesTheViewVerb()
    {
        var args = GhCatalog.BuildRead(new GhReadRequest("run", "view_log_failed", Number: 123));

        Assert.Equal(["run", "view", "123", "--log-failed"], args);
    }

    [Fact]
    public void SearchPutsTheQueryAfterDoubleDashSoADashedQueryIsSafe()
    {
        var args = GhCatalog.BuildRead(new GhReadRequest("search", "prs", Query: "-label:bug", Limit: 5));

        var fields = "number,title,repository,url,state";
        Assert.Equal(["search", "prs", "--json", fields, "--limit=5", "--", "-label:bug"], args);
    }

    [Fact]
    public void LimitIsAnIntegerFlagWithAFixedRange()
    {
        Assert.Contains("--limit=100", GhCatalog.BuildRead(new GhReadRequest("search", "repos", Query: "x", Limit: 100)));
        Assert.Throws<ArgumentException>(() => GhCatalog.BuildRead(new GhReadRequest("search", "repos", Query: "x", Limit: 101)));
        Assert.Throws<ArgumentException>(() => GhCatalog.BuildRead(new GhReadRequest("search", "repos", Query: "x", Limit: 0)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void NumberMustBeAPositiveInteger(int number)
    {
        Assert.Throws<ArgumentException>(() => GhCatalog.BuildRead(new GhReadRequest("pr", "view", Number: number)));
    }

    [Theory]
    [InlineData("-x")]
    [InlineData("--output")]
    [InlineData("a..b")]
    [InlineData("a b")]
    public void TargetThatLooksLikeAFlagOrHasBadCharactersIsRefused(string target)
    {
        Assert.Throws<ArgumentException>(() => GhCatalog.BuildRead(new GhReadRequest("workflow", "view", Target: target)));
    }

    [Fact]
    public void UnknownGroupOrWriteActionIsRefused()
    {
        Assert.Throws<ArgumentException>(() => GhCatalog.BuildRead(new GhReadRequest("auth", "status")));
        Assert.Throws<ArgumentException>(() => GhCatalog.BuildRead(new GhReadRequest("pr", "merge", Number: 7)));
    }

    [Fact]
    public void EveryReadRequestUsesAReadVerb()
    {
        foreach (var request in ReadRequests)
        {
            var args = GhCatalog.BuildRead(request);
            var verb = args[1];

            Assert.True(GhCatalog.ReadVerbs.Contains(verb), $"{request.Group} {request.Action} used verb '{verb}'.");
        }
    }

    [Fact]
    public void NoReadRequestCarriesABannedFlagOrAFileValue()
    {
        foreach (var request in ReadRequests)
        {
            foreach (var arg in GhCatalog.BuildRead(request))
            {
                Assert.DoesNotContain(arg, GhCatalog.BannedFlags, StringComparer.Ordinal);
                Assert.False(arg.StartsWith('@'), $"{request.Group} {request.Action} carried a file value: {arg}");
                Assert.False(GhCatalog.BannedFlags.Any(flag => arg.StartsWith(flag + "=", StringComparison.Ordinal)), arg);
            }
        }
    }

    [Theory]
    [InlineData("feat/x", true)]
    [InlineData("v1.2.3", true)]
    [InlineData("-x", false)]
    [InlineData("a..b", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void RefNameAcceptsOnlySafeNames(string name, bool valid)
    {
        Assert.Equal(valid, RefName.IsValid(name));
    }

    private static FakeGh RepoAndWrites(string baseRef = "dev", string head = "abc1234") =>
        new(args => args[0] == "repo" ? new GitResult(true, 0, "o/r\n")
            : args[0] == "pr" && args[1] == "view" ? new GitResult(true, 0, $"{{\"baseRefName\":\"{baseRef}\",\"headRefOid\":\"{head}\"}}")
            : new GitResult(true, 0, "done"));

    [Fact]
    public async Task PlannedCommentRunsOnceWithTheRepoPinned()
    {
        var gh = RepoAndWrites();
        var service = new GhWriteService(gh);

        var pending = await service.PlanAsync("repo", new GhWriteRequest("pr", "comment", Number: 7, Body: "hello"));
        var first = await service.ConfirmAsync(pending.Token);
        var second = await service.ConfirmAsync(pending.Token);

        Assert.Equal("pr comment 7 --body=hello --repo=o/r", string.Join(' ', pending.Arguments));
        Assert.True(first.Ok);
        Assert.False(second.Ok);
        Assert.Single(gh.Calls, c => c.StartsWith("pr comment", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ATokenPastItsLifetimeIsRefused()
    {
        var gh = RepoAndWrites();
        var clock = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        var service = new GhWriteService(gh, () => clock);
        var pending = await service.PlanAsync("repo", new GhWriteRequest("pr", "comment", Number: 7, Body: "hello"));

        clock = clock.AddMinutes(11);
        var result = await service.ConfirmAsync(pending.Token);

        Assert.False(result.Ok);
        Assert.DoesNotContain(gh.Calls, c => c.StartsWith("pr comment", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGitTokenIsNotAGhToken()
    {
        var gitToken = new SourceControlService(null!).Plan("C:\\repo", "stage", ["a.txt"]).Token;

        var result = await new GhWriteService(RepoAndWrites()).ConfirmAsync(gitToken);

        Assert.False(result.Ok);
    }

    [Fact]
    public async Task MergePinsTheHeadAndRefusesWhenTheBaseMovedAfterPlanning()
    {
        var baseRef = "dev";
        var gh = new FakeGh(args => args[0] == "repo" ? new GitResult(true, 0, "o/r\n")
            : args[0] == "pr" && args[1] == "view" ? new GitResult(true, 0, $"{{\"baseRefName\":\"{baseRef}\",\"headRefOid\":\"abc1234\"}}")
            : new GitResult(true, 0, "merged"));
        var service = new GhWriteService(gh);
        var pending = await service.PlanAsync("repo", new GhWriteRequest("pr", "merge", Number: 7, Method: "squash"));

        baseRef = "main";
        var result = await service.ConfirmAsync(pending.Token);

        Assert.Contains("--match-head-commit=abc1234", pending.Arguments);
        Assert.Contains("--squash", pending.Arguments);
        Assert.False(result.Ok);
        Assert.DoesNotContain(gh.Calls, c => c.StartsWith("pr merge", StringComparison.Ordinal));
    }

    [Fact]
    public void WriteBuilderRefusesReadsUnknownMethodsMissingPinsAndBadText()
    {
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("pr", "view", Number: 7)));
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("pr", "merge", Number: 7, Method: "fast"), "abc1234"));
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("pr", "merge", Number: 7, Method: "squash")));
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("issue", "create", Title: "@secret.txt")));
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("issue", "create", Title: "")));
    }

    [Fact]
    public void PrCreateBuildsTitleBodyAndBranches()
    {
        var args = GhWriteCatalog.Build(new GhWriteRequest("pr", "create", Title: "Add gh", Body: "text", Base: "dev", Head: "feat/x"));

        Assert.Equal(["pr", "create", "--title=Add gh", "--body=text", "--base=dev", "--head=feat/x"], args);
    }
}
