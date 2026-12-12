using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ToolPolicyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tool-policy-tests", Guid.NewGuid().ToString("N"));

    public ToolPolicyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static ToolPolicy Parse(string json)
    {
        Assert.True(ToolPolicy.TryParse(json, out var policy, out _));
        return policy!;
    }

    [Fact]
    public void Defaults_allow_a_normal_tool()
    {
        Assert.Equal(PolicyDecision.Allow, ToolPolicy.Defaults.Decide("ide_list_documents"));
    }

    [Fact]
    public void Request_asks_for_every_tool_in_the_category()
    {
        var policy = Parse("""{"categories":{"ide-read":"request"}}""");

        Assert.Equal(PolicyDecision.Ask, policy.Decide("ide_list_documents"));
        Assert.Equal(PolicyDecision.Ask, policy.Decide("ide_list_projects"));
        Assert.Equal(PolicyDecision.Allow, policy.Decide("ide_build"));
    }

    [Fact]
    public void Deny_refuses_the_category()
    {
        var policy = Parse("""{"categories":{"build-test":"deny"}}""");

        Assert.Equal(PolicyDecision.Refuse, policy.Decide("ide_build"));
        Assert.True(policy.IsDenied("ide_build"));
        Assert.False(policy.IsDenied("ide_list_documents"));
    }

    [Fact]
    public void Allow_on_a_dangerous_tool_leaves_the_scope_rule_to_the_gate()
    {
        var policy = Parse("""{"categories":{"process-exec":"allow"}}""");

        Assert.Equal(PolicyDecision.Allow, policy.Decide("script_run"));
    }

    [Fact]
    public void An_unknown_or_missing_tool_name_asks()
    {
        Assert.Equal(PolicyDecision.Ask, ToolPolicy.Defaults.Decide("no_such_tool"));
        Assert.Equal(PolicyDecision.Ask, ToolPolicy.Defaults.Decide(null));
    }

    [Fact]
    public void Server_control_can_not_be_denied_or_requested()
    {
        var policy = Parse("""{"categories":{"server-control":"deny"}}""");

        Assert.Equal(PolicyDecision.Allow, policy.Decide("server_control_set"));
        Assert.Equal(ToolMode.Allow, policy.ModeOf("server-control"));
    }

    [Fact]
    public void An_unknown_category_is_ignored_and_reported()
    {
        Assert.True(ToolPolicy.TryParse("""{"categories":{"nope":"deny","git":"deny"}}""", out var policy, out var problem));

        Assert.NotNull(problem);
        Assert.Equal(PolicyDecision.Refuse, policy!.Decide("git_status"));
    }

    [Fact]
    public void An_unknown_mode_is_treated_as_request_never_allow()
    {
        var policy = Parse("""{"categories":{"git":"permit"}}""");

        Assert.Equal(ToolMode.Request, policy.ModeOf("git"));
        Assert.Equal(PolicyDecision.Ask, policy.Decide("git_status"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[1,2]")]
    [InlineData("""{"categories":[1]}""")]
    public void A_file_that_does_not_parse_is_refused(string json)
    {
        Assert.False(ToolPolicy.TryParse(json, out var policy, out var problem));
        Assert.Null(policy);
        Assert.NotNull(problem);
    }

    [Fact]
    public void An_empty_categories_object_means_defaults()
    {
        var policy = Parse("""{"categories":{}}""");

        Assert.Equal(PolicyDecision.Allow, policy.Decide("ide_list_documents"));
    }

    [Fact]
    public void Strict_asks_for_dangerous_tools_and_allows_the_rest()
    {
        Assert.Equal(PolicyDecision.Ask, ToolPolicy.Strict.Decide("script_run"));
        Assert.Equal(PolicyDecision.Allow, ToolPolicy.Strict.Decide("ide_list_documents"));
    }

    [Fact]
    public void Catalog_marks_the_same_tools_dangerous_as_the_classifier()
    {
        foreach (var name in ToolCatalog.Names)
        {
            Assert.Equal(ToolClassification.IsDangerous(name), ToolCatalog.IsDangerous(name));
        }
    }

    [Fact]
    public void Catalog_covers_the_known_categories_only()
    {
        Assert.All(ToolCatalog.Names, name => Assert.Contains(ToolCatalog.CategoryOf(name)!, ToolCatalog.Categories));
    }

    private string Write(string json)
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void Store_with_no_file_uses_defaults()
    {
        var store = new ToolPolicyStore(Path.Combine(_dir, "missing.json"));

        Assert.Equal(PolicyDecision.Allow, store.Current().Decide("ide_list_documents"));
        Assert.Null(store.LastProblem);
    }

    [Fact]
    public void Store_rereads_a_changed_file()
    {
        var path = Write("""{"categories":{"git":"deny"}}""");
        var store = new ToolPolicyStore(path);
        Assert.Equal(PolicyDecision.Refuse, store.Current().Decide("git_status"));

        File.WriteAllText(path, """{"categories":{"git":"allow","config":"deny","files":"request"}}""");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        Assert.Equal(PolicyDecision.Allow, store.Current().Decide("git_status"));
    }

    [Fact]
    public void Store_keeps_the_last_good_policy_when_the_file_goes_bad()
    {
        var path = Write("""{"categories":{"git":"deny"}}""");
        var store = new ToolPolicyStore(path);
        Assert.Equal(PolicyDecision.Refuse, store.Current().Decide("git_status"));

        File.WriteAllText(path, "{ not json, truncated");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        Assert.Equal(PolicyDecision.Refuse, store.Current().Decide("git_status"));
        Assert.NotNull(store.LastProblem);
    }

    [Fact]
    public void Store_with_a_bad_file_and_no_last_good_policy_is_strict()
    {
        var store = new ToolPolicyStore(Write("{ not json"));

        Assert.Equal(PolicyDecision.Ask, store.Current().Decide("script_run"));
        Assert.NotNull(store.LastProblem);
    }

    [Fact]
    public void Store_survives_a_file_locked_by_the_writer()
    {
        var path = Write("""{"categories":{"git":"deny"}}""");
        var store = new ToolPolicyStore(path);
        Assert.Equal(PolicyDecision.Refuse, store.Current().Decide("git_status"));

        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));

        Assert.Equal(PolicyDecision.Refuse, store.Current().Decide("git_status"));
    }
}

public sealed class ToolPolicyStatusTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tool-policy-status-tests", Guid.NewGuid().ToString("N"));

    public ToolPolicyStatusTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Status_lists_the_modes_that_are_not_the_default()
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, """{"categories":{"git":"deny","files":"request"}}""");

        var status = new ToolPolicyStore(path).Status();

        Assert.Equal("deny", status.Modes["git"]);
        Assert.Equal("request", status.Modes["files"]);
        Assert.Null(status.Problem);
        Assert.False(status.Strict);
    }

    [Fact]
    public void Status_reports_the_problem_and_strict_for_a_bad_file()
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, "{ nope");

        var status = new ToolPolicyStore(path).Status();

        Assert.True(status.Strict);
        Assert.NotNull(status.Problem);
        Assert.Empty(status.Modes);
    }
}
