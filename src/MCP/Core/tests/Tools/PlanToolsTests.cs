using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using AiDevHelpers.Helpers.ModelServerHelper;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class PlanToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "plan-tools-tests", Guid.NewGuid().ToString("N"));

    private PlanTools _tools = Tools("calling-ai");

    public PlanToolsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        PlanTools.GeneratorFactory = null;
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private const string Units = "[{\"title\":\"Settings\",\"body\":\"Add the key.\"},{\"title\":\"Registry\",\"body\":\"Add the store.\"}]";

    private JsonElement Call(string action, string name = "repo-management", string? title = null, string? units = null, int unit = 0, string? status = null, string? findings = null, string? reason = null, string? worktree = null, string? branch = null, string? commit = null, bool? questions = null, string? question = null)
    {
        var json = _tools.Plan(_root, action, name, title, units, unit, status, findings, reason, worktree, branch, commit, questions, question).GetAwaiter().GetResult();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static PlanTools Tools(string difficultType, string orchestratorType = "plan-orchestrator")
    {
        var models = new ModelServerOptions();
        models.ModelTypes["hard"] = new ModelTypeSetting { Target = "router", Model = "qwen" };
        return new PlanTools(
            Options.Create(new CodeWorkOptions { DifficultModelType = difficultType }),
            Options.Create(models),
            Options.Create(new PlanOptions { OrchestratorModelType = orchestratorType }));
    }

    private static FakeHandler UseModel(HttpStatusCode status = HttpStatusCode.OK, string body = "{\"response\":\"Looks fine.\"}")
    {
        var handler = new FakeHandler(status, body);
        PlanTools.GeneratorFactory = () => new ModelServerGenerator(
            new HttpClient(handler), new Uri("http://localhost:11435"), (_, _) => Task.CompletedTask);
        return handler;
    }

    private string PlanPath() => Path.Combine(_root, "docs", "plans", "repo-management.md");

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public void Create_writes_the_plan_with_every_unit_pending()
    {
        var result = Call("create", title: "Repo management", units: Units);

        Assert.True(result.GetProperty("ok").GetBoolean());
        var text = File.ReadAllText(Path.Combine(_root, "docs", "plans", "repo-management.md"));
        Assert.Contains("# Repo management", text);
        Assert.Contains("### Unit 1: Settings", text);
        Assert.Contains("### Unit 2: Registry", text);
        Assert.Equal(2, text.Split("Status: pending").Length - 1);
    }

    [Fact]
    public void Create_refuses_a_plan_that_already_exists()
    {
        Call("create", title: "First", units: Units);

        var again = Call("create", title: "Second", units: Units);

        Assert.False(again.GetProperty("ok").GetBoolean());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData("Upper")]
    public void Create_refuses_a_name_that_is_not_a_plain_slug(string name)
    {
        var result = Call("create", name: name, title: "T", units: Units);

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(Path.Combine(_root, "docs", "plans", name + ".md")));
    }

    [Fact]
    public void Read_returns_each_unit_with_its_status()
    {
        Call("create", title: "Repo management", units: Units);

        var result = Call("read");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var units = result.GetProperty("units");
        Assert.Equal(2, units.GetArrayLength());
        Assert.Equal("Settings", units[0].GetProperty("title").GetString());
        Assert.Equal("pending", units[0].GetProperty("status").GetString());
    }

    [Fact]
    public void Set_status_changes_only_the_named_unit()
    {
        Call("create", title: "Repo management", units: Units);

        var result = Call("set_status", unit: 1, status: "done");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var units = Call("read").GetProperty("units");
        Assert.Equal("done", units[0].GetProperty("status").GetString());
        Assert.Equal("pending", units[1].GetProperty("status").GetString());
    }

    [Fact]
    public void Set_status_refuses_a_unit_that_does_not_exist_or_an_unknown_status()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("set_status", unit: 9, status: "done").GetProperty("ok").GetBoolean());
        Assert.False(Call("set_status", unit: 1, status: "maybe").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Start_is_refused_until_the_unit_has_a_review()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_router_review_records_the_model_and_findings_and_then_start_is_allowed()
    {
        _tools = Tools("hard");
        var model = UseModel();
        Call("create", title: "Repo management", units: Units);

        var review = Call("review", unit: 1);

        Assert.True(review.GetProperty("ok").GetBoolean());
        var text = File.ReadAllText(PlanPath());
        Assert.Contains("Review: model=qwen prompt=", text);
        Assert.Contains("Looks fine.", text);
        Assert.Contains("Add the key.", model.Bodies[0]);
        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_chat_type_review_hands_off_the_prompt_and_records_nothing()
    {
        Call("create", title: "Repo management", units: Units);

        var review = Call("review", unit: 1);

        Assert.True(review.GetProperty("ok").GetBoolean());
        Assert.True(review.GetProperty("handoff").GetBoolean());
        Assert.Contains("Add the key.", review.GetProperty("prompt").GetString());
        Assert.DoesNotContain("Review:", File.ReadAllText(PlanPath()));
        Assert.False(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_chat_type_review_records_the_findings_the_calling_ai_returns()
    {
        Call("create", title: "Repo management", units: Units);

        var review = Call("review", unit: 1, findings: "Checked: fine.");

        Assert.True(review.GetProperty("ok").GetBoolean());
        var text = File.ReadAllText(PlanPath());
        Assert.Contains("Review: model=sonnet prompt=", text);
        Assert.Contains("Checked: fine.", text);
        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_review_request_carries_only_the_unit_being_reviewed()
    {
        Call("create", title: "Repo management", units: Units);

        var review = Call("review", unit: 1);

        var prompt = review.GetProperty("prompt").GetString();
        Assert.Contains("Add the key.", prompt);
        Assert.DoesNotContain("Add the store.", prompt);
    }

    [Fact]
    public void A_review_request_asks_for_structured_findings()
    {
        Call("create", title: "Repo management", units: Units);

        var review = Call("review", unit: 1);

        Assert.Contains("[high|medium|low]", review.GetProperty("prompt").GetString());
    }

    [Fact]
    public void Start_is_refused_when_the_unit_body_changed_after_its_review()
    {
        Call("create", title: "Repo management", units: Units);
        Call("review", unit: 1, findings: "Checked: fine.");
        File.WriteAllText(PlanPath(), File.ReadAllText(PlanPath()).Replace("Add the key.", "Add the key and a migration."));

        Assert.False(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Start_is_still_allowed_when_only_another_unit_changed_after_the_review()
    {
        Call("create", title: "Repo management", units: Units);
        Call("review", unit: 1, findings: "Checked: fine.");
        File.WriteAllText(PlanPath(), File.ReadAllText(PlanPath()).Replace("Add the store.", "Add the store and a cache."));

        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void An_unset_difficult_type_is_an_error_and_the_unit_stays_blocked()
    {
        _tools = Tools(string.Empty);
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("review", unit: 1).GetProperty("ok").GetBoolean());
        Assert.False(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_difficult_type_with_no_model_types_entry_is_an_error()
    {
        _tools = Tools("nope");
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("review", unit: 1).GetProperty("ok").GetBoolean());
        Assert.DoesNotContain("Review:", File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void An_unreachable_model_records_no_review_and_the_unit_stays_blocked()
    {
        _tools = Tools("hard");
        UseModel(HttpStatusCode.InternalServerError, "{\"error\":\"down\"}");
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("review", unit: 1).GetProperty("ok").GetBoolean());
        Assert.DoesNotContain("Review:", File.ReadAllText(PlanPath()));
        Assert.False(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Read_and_set_status_still_work_with_a_review_line_present()
    {
        _tools = Tools("hard");
        UseModel();
        Call("create", title: "Repo management", units: Units);
        Call("review", unit: 1);

        Assert.Equal("pending", Call("read").GetProperty("units")[0].GetProperty("status").GetString());
        Assert.True(Call("set_status", unit: 1, status: "done").GetProperty("ok").GetBoolean());
        Assert.Equal("done", Call("read").GetProperty("units")[0].GetProperty("status").GetString());
    }

    [Fact]
    public void A_second_review_replaces_the_first_review_line()
    {
        Call("create", title: "Repo management", units: Units);
        Call("review", unit: 1, findings: "First.");

        Call("review", unit: 1, findings: "Second.");

        var text = File.ReadAllText(PlanPath());
        Assert.Equal(1, text.Split("Review: ").Length - 1);
        Assert.Contains("Second.", text);
        Assert.DoesNotContain("First.", text);
    }

    [Fact]
    public void Create_starts_the_plan_as_a_draft_with_the_state_under_the_title()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.Contains("# Repo management\nState: draft\n", File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void Approve_moves_a_draft_to_approved_and_refuses_it_again()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.True(Call("approve").GetProperty("ok").GetBoolean());
        Assert.Contains("State: approved", File.ReadAllText(PlanPath()));
        Assert.False(Call("approve").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_plan_without_a_state_line_reads_as_a_draft()
    {
        Directory.CreateDirectory(Path.Combine(_root, "docs", "plans"));
        File.WriteAllText(PlanPath(), "# Repo management\n\n## Units\n\n### Unit 1: Settings\nStatus: pending\n");

        Assert.True(Call("approve").GetProperty("ok").GetBoolean());
        Assert.Contains("State: approved", File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void Next_returns_the_first_unit_not_done_with_its_title_and_body()
    {
        Call("create", title: "Repo management", units: Units);

        var first = Call("next");
        Assert.Equal(1, first.GetProperty("number").GetInt32());
        Assert.Equal("Settings", first.GetProperty("title").GetString());
        Assert.Equal("Add the key.", first.GetProperty("body").GetString());

        Call("set_status", unit: 1, status: "done");
        Assert.Equal(2, Call("next").GetProperty("number").GetInt32());
    }

    [Fact]
    public void The_state_becomes_done_when_every_unit_is_done()
    {
        Call("create", title: "Repo management", units: Units);
        Call("set_status", unit: 1, status: "done");
        Assert.DoesNotContain("State: done", File.ReadAllText(PlanPath()));

        Call("set_status", unit: 2, status: "done");

        Assert.Contains("State: done", File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void Archive_is_refused_until_the_plan_is_done_and_then_moves_the_file()
    {
        Call("create", title: "Repo management", units: Units);
        Assert.False(Call("archive").GetProperty("ok").GetBoolean());

        Call("set_status", unit: 1, status: "done");
        Call("set_status", unit: 2, status: "done");
        Assert.True(Call("archive").GetProperty("ok").GetBoolean());

        Assert.False(File.Exists(PlanPath()));
        var archived = Path.Combine(_root, "docs", "plans", "archived", "repo-management.md");
        Assert.Contains("State: archived", File.ReadAllText(archived));
    }

    [Fact]
    public void Revise_keeps_done_units_replaces_the_rest_and_records_the_change()
    {
        Call("create", title: "Repo management", units: Units);
        Call("set_status", unit: 1, status: "done");

        var result = Call("revise", units: "[{\"title\":\"Replacement\",\"body\":\"New work.\"}]", reason: "Scope changed.");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var text = File.ReadAllText(PlanPath());
        Assert.Contains("Change: Scope changed.", text);
        Assert.DoesNotContain("### Unit 2: Registry", text);
        Assert.Contains("### Unit 2: Replacement", text);
        Assert.Contains("New work.", text);
        var units = Call("read").GetProperty("units");
        Assert.Equal(2, units.GetArrayLength());
        Assert.Equal("done", units[0].GetProperty("status").GetString());
        Assert.Equal("pending", units[1].GetProperty("status").GetString());
    }

    [Fact]
    public void Revise_needs_a_reason()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("revise", units: "[{\"title\":\"Replacement\"}]").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Implement_writes_the_steps_for_each_unit()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        var result = Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var text = File.ReadAllText(Path.Combine(_root, "docs", "plans", "implement-repo-management.md"));
        Assert.Contains("## Unit 1: Settings", text);
        Assert.Contains("## Unit 2: Registry", text);
        Assert.Equal(2, text.Split("- [ ] Write the failing test").Length - 1);
        Assert.Equal(2, text.Split("- [ ] Commit").Length - 1);
    }

    [Fact]
    public void Implement_refuses_a_draft_plan()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Implement_needs_the_worktree_and_the_branch()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Assert.False(Call("implement").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Implement_records_the_worktree_branch_and_implementing_state_in_the_plan_header()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var text = File.ReadAllText(PlanPath());
        Assert.Contains("State: implementing", text);
        Assert.Contains("Worktree: F:\\wt\\repo", text);
        Assert.Contains("Branch: feat/repo", text);
    }

    [Fact]
    public void Implement_leaves_the_unit_statuses_and_bodies_of_the_plan_alone()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var text = File.ReadAllText(PlanPath());
        Assert.Equal(2, text.Split("Status: pending").Length - 1);
        Assert.Contains("Add the store.", text);
        Assert.DoesNotContain("- [ ]", text);
    }

    [Fact]
    public void A_done_unit_records_its_commit_directly_under_the_status_line()
    {
        Call("create", title: "Repo management", units: Units);

        Call("set_status", unit: 1, status: "done", commit: "abc123");

        Assert.Contains("Status: done\nCommit: abc123", File.ReadAllText(PlanPath()).Replace("\r\n", "\n"));
    }

    [Fact]
    public void A_questions_flag_is_stored_under_the_status_line_and_read_back()
    {
        Call("create", title: "Repo management", units: Units);

        Call("set_status", unit: 1, status: "held", questions: true);

        Assert.Contains("Status: held\nQuestions: yes", File.ReadAllText(PlanPath()).Replace("\r\n", "\n"));
        Assert.True(Call("read").GetProperty("units")[0].GetProperty("questions").GetBoolean());
    }

    [Fact]
    public void A_questions_flag_is_cleared_when_set_to_false()
    {
        Call("create", title: "Repo management", units: Units);
        Call("set_status", unit: 1, status: "held", questions: true);

        Call("set_status", unit: 1, status: "pending", questions: false);

        Assert.DoesNotContain("Questions: yes", File.ReadAllText(PlanPath()));
        Assert.False(Call("read").GetProperty("units")[0].GetProperty("questions").GetBoolean());
    }

    [Fact]
    public void Next_skips_held_units()
    {
        Call("create", title: "Repo management", units: Units);
        Call("set_status", unit: 1, status: "held");

        Assert.Equal(2, Call("next").GetProperty("number").GetInt32());
    }

    [Fact]
    public void Next_and_implement_return_the_orchestrator_model()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        var next = Call("next");
        Assert.Equal("plan-orchestrator", next.GetProperty("orchestrator").GetProperty("modelType").GetString());
        Assert.Equal("haiku", next.GetProperty("orchestrator").GetProperty("model").GetString());

        var implement = Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");
        Assert.Equal("plan-orchestrator", implement.GetProperty("orchestrator").GetProperty("modelType").GetString());
        Assert.Equal("haiku", implement.GetProperty("orchestrator").GetProperty("model").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("hard")]
    public void Implement_refuses_an_orchestrator_type_that_cannot_run_a_unit_and_writes_nothing(string orchestratorType)
    {
        _tools = Tools("calling-ai", orchestratorType);
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        var result = Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(Path.Combine(_root, "docs", "plans", "implement-repo-management.md")));
        Assert.Contains("State: approved", File.ReadAllText(PlanPath()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("hard")]
    public void Next_still_returns_the_unit_with_an_orchestrator_error_for_a_bad_orchestrator_type(string orchestratorType)
    {
        _tools = Tools("calling-ai", orchestratorType);
        Call("create", title: "Repo management", units: Units);

        var next = Call("next");

        Assert.True(next.GetProperty("ok").GetBoolean());
        Assert.Equal("Settings", next.GetProperty("title").GetString());
        Assert.Equal("Add the key.", next.GetProperty("body").GetString());
        Assert.False(string.IsNullOrWhiteSpace(next.GetProperty("orchestratorError").GetString()));
    }

    [Fact]
    public void Consult_on_a_chat_type_hands_off_the_prompt_and_leaves_the_plan_unchanged()
    {
        Call("create", title: "Repo management", units: Units);
        var before = File.ReadAllText(PlanPath());

        var result = Call("consult", unit: 1, question: "Which file holds the key?");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.True(result.GetProperty("handoff").GetBoolean());
        Assert.Equal("sonnet", result.GetProperty("model").GetString());
        var prompt = result.GetProperty("prompt").GetString();
        Assert.Contains("Settings", prompt);
        Assert.Contains("Add the key.", prompt);
        Assert.Contains("Which file holds the key?", prompt);
        Assert.Equal(before, File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void Consult_on_a_router_type_returns_the_answer_and_sends_the_unit_and_the_question()
    {
        _tools = Tools("hard");
        var model = UseModel();
        Call("create", title: "Repo management", units: Units);
        var before = File.ReadAllText(PlanPath());

        var result = Call("consult", unit: 1, question: "Which file holds the key?");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal("Looks fine.", result.GetProperty("answer").GetString());
        Assert.Equal("qwen", result.GetProperty("model").GetString());
        Assert.Contains("Settings", model.Bodies[0]);
        Assert.Contains("Add the key.", model.Bodies[0]);
        Assert.Contains("Which file holds the key?", model.Bodies[0]);
        Assert.Equal(before, File.ReadAllText(PlanPath()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Consult_refuses_a_blank_question(string question)
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("consult", unit: 1, question: question).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Consult_refuses_a_unit_that_does_not_exist()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("consult", unit: 9, question: "Why?").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Consult_refuses_an_unset_difficult_type()
    {
        _tools = Tools(string.Empty);
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("consult", unit: 1, question: "Why?").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Consult_refuses_an_unreachable_model()
    {
        _tools = Tools("hard");
        UseModel(HttpStatusCode.InternalServerError, "{\"error\":\"down\"}");
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("consult", unit: 1, question: "Why?").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Consult_refuses_a_blank_router_reply()
    {
        _tools = Tools("hard");
        UseModel(body: "{\"response\":\"\"}");
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("consult", unit: 1, question: "Why?").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Implement_puts_a_merge_step_after_the_commit_step_of_each_unit()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var text = File.ReadAllText(Path.Combine(_root, "docs", "plans", "implement-repo-management.md"));
        Assert.Equal(2, text.Split("- [ ] Merge the branch").Length - 1);
        Assert.Equal(2, text.Split("- [ ] Commit the unit on the worktree branch.\n- [ ] Merge the branch").Length - 1);
    }
}
