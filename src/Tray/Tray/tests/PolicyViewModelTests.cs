using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class PolicyViewModelTests
{
    private sealed class FakeRunner(bool ok = true, string message = "") : IElevatedRunner
    {
        public List<string> Calls { get; } = [];

        public Task<PolicyApplyResult> Apply(string changes, CancellationToken ct)
        {
            Calls.Add(changes);
            return Task.FromResult(new PolicyApplyResult(ok, message));
        }

        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct) =>
            throw new InvalidOperationException("The Policy tab no longer runs a script.");
    }

    private static PolicyViewModel Model(FakeRunner runner) => new(runner.Apply);

    private static PolicyRow Row(PolicyViewModel model, string category) => model.Rows.Single(row => row.Category == category);

    [Fact]
    public void There_is_a_row_for_every_category_with_its_tool_count()
    {
        var model = Model(new FakeRunner());

        Assert.Equal(ToolCatalog.Categories, model.Rows.Select(row => row.Category));
        Assert.True(Row(model, "git").ToolCount > 0);
        Assert.True(Row(model, "server-control").IsFixed);
        Assert.False(Row(model, "git").IsFixed);
    }

    [Fact]
    public void Editing_a_row_makes_it_pending()
    {
        var model = Model(new FakeRunner());

        Row(model, "git").Mode = "deny";

        Assert.Equal(1, model.PendingCount);
        Assert.True(Row(model, "git").IsChanged);
    }

    [Fact]
    public async Task Apply_sends_only_the_changed_rows_to_the_script()
    {
        var runner = new FakeRunner();
        var model = Model(runner);
        Row(model, "git").Mode = "deny";
        Row(model, "files").Mode = "request";

        await model.ApplyAsync(CancellationToken.None);

        Assert.Equal("files=request;git=deny", Assert.Single(runner.Calls));
        Assert.Equal(0, model.PendingCount);
        Assert.NotNull(model.Message);
    }

    [Fact]
    public async Task Apply_that_fails_keeps_the_rows_pending_and_shows_the_reason()
    {
        var runner = new FakeRunner(ok: false, message: "pin does not match");
        var model = Model(runner);
        Row(model, "git").Mode = "deny";

        await model.ApplyAsync(CancellationToken.None);

        Assert.Equal(1, model.PendingCount);
        Assert.Contains("pin does not match", model.Message);
    }

    [Fact]
    public async Task Apply_with_nothing_pending_does_not_run_the_script()
    {
        var runner = new FakeRunner();
        var model = Model(runner);

        await model.ApplyAsync(CancellationToken.None);

        Assert.Empty(runner.Calls);
        Assert.NotNull(model.Message);
    }

    [Fact]
    public void The_server_report_sets_the_applied_modes()
    {
        var model = Model(new FakeRunner());

        model.ShowServer(new PolicyStatus(new Dictionary<string, string> { ["git"] = "deny" }, null, false));

        Assert.Equal("deny", Row(model, "git").Applied);
        Assert.Equal("deny", Row(model, "git").Mode);
        Assert.Equal("allow", Row(model, "files").Applied);
        Assert.Equal(0, model.PendingCount);
    }

    [Fact]
    public void The_server_report_does_not_overwrite_a_pending_pick()
    {
        var model = Model(new FakeRunner());
        Row(model, "git").Mode = "request";

        model.ShowServer(new PolicyStatus(new Dictionary<string, string>(), null, false));

        Assert.Equal("request", Row(model, "git").Mode);
        Assert.Equal("allow", Row(model, "git").Applied);
        Assert.Equal(1, model.PendingCount);
    }

    [Fact]
    public void An_unreachable_server_is_said_so()
    {
        var model = Model(new FakeRunner());

        model.ShowServer(null);

        Assert.Contains("not running", model.ServerText);
    }

    [Fact]
    public void A_server_problem_is_shown_and_strict_has_its_own_text()
    {
        var model = Model(new FakeRunner());

        model.ShowServer(new PolicyStatus(new Dictionary<string, string>(), "bad file", true));

        Assert.Contains("bad file", model.ServerText);
        Assert.Contains("asking before every dangerous tool", model.ServerText);
    }

    [Fact]
    public void Health_parse_reads_modes_problem_and_strict()
    {
        var status = PolicyHealth.Parse("""{"ok":true,"policy":{"modes":{"git":"deny"},"problem":"p","strict":true}}""");

        Assert.NotNull(status);
        Assert.Equal("deny", status!.Modes["git"]);
        Assert.Equal("p", status.Problem);
        Assert.True(status.Strict);
    }

    [Theory]
    [InlineData("""{"ok":true}""")]
    [InlineData("not json")]
    [InlineData("""{"policy":3}""")]
    public void Health_parse_returns_null_without_a_policy_block(string body)
    {
        Assert.Null(PolicyHealth.Parse(body));
    }
}
