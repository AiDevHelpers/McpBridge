using System.Diagnostics;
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
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
    }

    private const string Units = "[{\"title\":\"Settings\",\"body\":\"- [ ] Add the key.\"},{\"title\":\"Registry\",\"body\":\"- [ ] Add the store.\"}]";
    [Fact]
    public void Default_implementation_prompt_format_is_read_back_by_PlanDocument()
    {
        // The example block in the default prompt, with its placeholders filled in, must be a plan the parser reads.
        var prompt = AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver.DefaultImplementationPrompt;
        var start = prompt.IndexOf("## Units", StringComparison.Ordinal);
        var end = prompt.IndexOf("\n\nNumber units", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "The default prompt must quote a ## Units example block.");

        var example = prompt[start..end]
            .Replace("<title>", "Settings", StringComparison.Ordinal)
            .Replace("<step>", "Add the key.", StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(_root, "docs", "plans"));
        File.WriteAllText(Path.Combine(_root, "docs", "plans", "impl-format.md"), "# Converted\nState: draft\n\n" + example + "\n");

        var read = Call("read", name: "impl-format");

        Assert.True(read.GetProperty("ok").GetBoolean());
        var units = read.GetProperty("units").EnumerateArray().ToList();
        Assert.Equal(2, units.Count);
        Assert.Equal(1, units[0].GetProperty("number").GetInt32());
        Assert.Equal("Settings", units[0].GetProperty("title").GetString());
        Assert.Equal("pending", units[0].GetProperty("status").GetString());
        Assert.Equal(2, units[1].GetProperty("number").GetInt32());
        Assert.Equal("pending", units[1].GetProperty("status").GetString());
        Assert.Contains("- [ ] Add the key.", File.ReadAllText(Path.Combine(_root, "docs", "plans", "impl-format.md")), StringComparison.Ordinal);
    }


    private string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = _root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private void InitRepo()
    {
        Git("init", "-q");
        Git("config", "user.email", "plan@example.com");
        Git("config", "user.name", "Plan Test");
    }

    private JsonElement Call(string action, string name = "repo-management", string? title = null, string? units = null, int unit = 0, string? status = null, string? findings = null, string? reason = null, string? worktree = null, string? branch = null, string? commit = null, bool? questions = null, string? question = null, string? stage = null, bool? resetLoop = null, string? context = null)
    {
        // Reviews need a goal context first; tests that are not about that gate record a goal here.
        if (action == "review" && !File.Exists(Path.Combine(_root, "docs", "plans", "context-" + name + ".md")))
        {
            Call("context", name, stage: "goal", context: "Test goal for " + name);
        }

        var json = _tools.Plan(_root, action, name, title, units, unit, status, findings, reason, worktree, branch, commit, questions, question, stage, resetLoop, context).GetAwaiter().GetResult();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static PlanTools Tools(string difficultType, string orchestratorType = "plan-orchestrator", int maxConcurrent = 4)
    {
        var models = new ModelServerOptions();
        models.ModelTypes["hard"] = new ModelTypeSetting { Target = "router", Model = "qwen" };
        return new PlanTools(
            Options.Create(new CodeWorkOptions { DifficultModelType = difficultType }),
            Options.Create(models),
            Options.Create(new PlanOptions { OrchestratorModelType = orchestratorType, MaxConcurrentUnits = maxConcurrent }));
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
    public void Range_reports_do_units_1_to_N_from_the_converted_plan()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");
        Call("convert", findings: ConvertedReply);

        var result = Call("range");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal(2, result.GetProperty("units").GetInt32());
        Assert.Equal("do units 1 to 2", result.GetProperty("command").GetString());
    }

    [Fact]
    public void Range_refuses_when_there_is_no_converted_plan()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Assert.False(Call("range").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Range_refuses_a_converted_plan_with_no_units()
    {
        Call("create", title: "Repo management", units: Units);
        Directory.CreateDirectory(Path.Combine(_root, "docs", "plans"));
        File.WriteAllText(ConvertedPath(), "Sure, here it is.\n");

        Assert.False(Call("range").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Range_counts_the_units_in_the_file_not_a_remembered_count()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");
        Call("convert", findings: ConvertedReply);
        File.WriteAllText(ConvertedPath(), ConvertedReply + "\n### Unit 3: Docs\nStatus: pending\n\n- [ ] Write the docs.\n");

        var result = Call("range");

        Assert.Equal(3, result.GetProperty("units").GetInt32());
        Assert.Equal("do units 1 to 3", result.GetProperty("command").GetString());
    }

    private static int RecheckLimit(string root) =>
        new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(
            AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(),
            AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Repo(root)).ReviewRecheckLimit();

    [Fact]
    public void Recheck_allows_passes_up_to_the_limit_then_asks_the_person()
    {
        Call("create", title: "Repo management", units: Units);
        var limit = RecheckLimit(_root);

        for (var pass = 1; pass <= limit; pass++)
        {
            var allowed = Call("recheck", stage: "plan");
            Assert.True(allowed.GetProperty("allowed").GetBoolean());
            Assert.Equal(pass, allowed.GetProperty("passesUsed").GetInt32());
        }

        var past = Call("recheck", stage: "plan");
        Assert.False(past.GetProperty("allowed").GetBoolean());
        Assert.True(past.GetProperty("ask").GetBoolean());
        Assert.Equal(limit, past.GetProperty("passesUsed").GetInt32());
    }

    [Fact]
    public void Recheck_counts_each_stage_separately()
    {
        Call("create", title: "Repo management", units: Units);
        Call("recheck", stage: "plan");

        var implementation = Call("recheck", stage: "implementation");

        Assert.True(implementation.GetProperty("allowed").GetBoolean());
        Assert.Equal(1, implementation.GetProperty("passesUsed").GetInt32());
    }

    [Fact]
    public void Recheck_with_resetLoop_at_the_limit_restarts_that_stage_count()
    {
        Call("create", title: "Repo management", units: Units);
        var limit = RecheckLimit(_root);
        for (var pass = 1; pass <= limit; pass++)
        {
            Call("recheck", stage: "plan");
        }

        Call("context", stage: "problem", context: "Flagged: the planner section");
        var reset = Call("recheck", stage: "plan", resetLoop: true);

        Assert.True(reset.GetProperty("allowed").GetBoolean());
        Assert.Equal(1, reset.GetProperty("passesUsed").GetInt32());
        Assert.Contains("Rechecks reset", File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void Recheck_reset_needs_a_problem_entry_since_the_last_reset()
    {
        Call("create", title: "Repo management", units: Units);
        var limit = RecheckLimit(_root);
        for (var pass = 1; pass <= limit; pass++)
        {
            Call("recheck", stage: "plan");
        }

        Assert.False(Call("recheck", stage: "plan", resetLoop: true).GetProperty("ok").GetBoolean());

        Call("context", stage: "problem", context: "Flagged: coverage rules");
        Assert.True(Call("recheck", stage: "plan", resetLoop: true).GetProperty("allowed").GetBoolean());

        for (var pass = 2; pass <= limit; pass++)
        {
            Call("recheck", stage: "plan");
        }

        Assert.False(Call("recheck", stage: "plan", resetLoop: true).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Context_refuses_an_unknown_stage()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("context", stage: "other", context: "x").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Context_refuses_empty_text()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("context", stage: "goal", context: "   ").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Review_refuses_until_a_goal_context_exists()
    {
        Call("create", title: "Repo management", units: Units);

        var reply = _tools.Plan(_root, "review", "repo-management", unit: 1).GetAwaiter().GetResult();

        Assert.False(JsonDocument.Parse(reply).RootElement.GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(Path.Combine(_root, "docs", "plans", "context-repo-management.md")));
    }

    [Fact]
    public void Context_entries_are_kept_in_the_context_file_and_counted()
    {
        Call("create", title: "Repo management", units: Units);

        Call("context", stage: "goal", context: "Goal: gate runs package updates");
        var problem = Call("context", stage: "problem", context: "Flagged: Installer override");

        var text = File.ReadAllText(Path.Combine(_root, "docs", "plans", "context-repo-management.md"));
        Assert.Contains("## goal ", text);
        Assert.Contains("Goal: gate runs package updates", text);
        Assert.Equal(1, problem.GetProperty("problems").GetInt32());
    }

    [Fact]
    public void Review_request_carries_the_goal_and_the_flagged_areas()
    {
        Call("create", title: "Repo management", units: Units);
        Call("context", stage: "goal", context: "GOAL-TEXT");
        Call("context", stage: "problem", context: "PROBLEM-TEXT");

        var reply = Call("review", unit: 1);
        var prompt = reply.GetProperty("prompt").GetString() ?? string.Empty;

        Assert.Contains("GOAL-TEXT", prompt);
        Assert.Contains("PROBLEM-TEXT", prompt);
    }

    [Fact]
    public void Recheck_reset_is_refused_before_the_limit_even_with_a_problem_entry()
    {
        Call("create", title: "Repo management", units: Units);
        Call("recheck", stage: "plan");
        Call("context", stage: "problem", context: "Flagged: early");

        var reply = Call("recheck", stage: "plan", resetLoop: true);

        Assert.False(reply.GetProperty("ok").GetBoolean());
        Assert.Equal(1, Call("recheck", stage: "plan").GetProperty("passesUsed").GetInt32() - 1);
    }

    [Fact]
    public void Recheck_refuses_an_unknown_stage()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("recheck", stage: "other").GetProperty("ok").GetBoolean());
    }

    [Theory]
    [InlineData("skills/make-plan.md", "make-plan")]
    [InlineData("skills/implement-plan.md", "implement-plan")]
    public void Embedded_skill_carries_its_frontmatter_name(string resource, string name)
    {
        using var stream = typeof(PlanTools).Assembly.GetManifestResourceStream(resource);
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!);
        Assert.Contains($"name: {name}\n", reader.ReadToEnd().ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("make-plan")]
    [InlineData("implement-plan")]
    public void The_repo_keeps_no_loaded_skill_folder_for_a_plan_skill(string name)
    {
        Assert.False(Directory.Exists(Path.Combine(RepoRoot(), ".claude", "skills", name)));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".claude", "skills")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("No repo root with .claude/skills above the test binaries.");
    }

    private const string ConvertedReply = "## Units\n\n### Unit 1: Settings\nStatus: pending\n\n- [ ] Add the key.\n\n### Unit 2: Registry\nStatus: pending\n\n- [ ] Add the store.\n";

    private string ConvertedPath() => Path.Combine(_root, "docs", "plans", "converted-repo-management.md");

    [Fact]
    public void Convert_refuses_a_plan_that_is_not_approved()
    {
        UseModel(body: JsonSerializer.Serialize(new { response = ConvertedReply }));
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("convert").GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(ConvertedPath()));
    }

    [Fact]
    public void Convert_writes_the_reply_with_its_units_and_sends_the_implementation_prompt()
    {
        _tools = Tools("hard");
        var handler = UseModel(body: JsonSerializer.Serialize(new { response = ConvertedReply }));
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        var result = Call("convert");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal(2, result.GetProperty("units").GetInt32());
        var text = File.ReadAllText(ConvertedPath());
        Assert.Contains("### Unit 2: Registry", text);
        Assert.Contains("Convert the approved plan", handler.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Convert_writes_nothing_when_the_reply_has_no_units()
    {
        _tools = Tools("hard");
        UseModel(body: JsonSerializer.Serialize(new { response = "Sure, here it is." }));
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Assert.False(Call("convert").GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(ConvertedPath()));
    }

    [Fact]
    public void Convert_writes_nothing_when_the_model_fails()
    {
        _tools = Tools("hard");
        UseModel(HttpStatusCode.InternalServerError, "{\"error\":\"down\"}");
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Assert.False(Call("convert").GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(ConvertedPath()));
    }

    [Fact]
    public void Convert_hands_off_to_a_chat_model_and_records_the_findings_it_returns()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        var handoff = Call("convert");
        Assert.True(handoff.GetProperty("handoff").GetBoolean());
        Assert.False(File.Exists(ConvertedPath()));

        var recorded = Call("convert", findings: ConvertedReply);
        Assert.True(recorded.GetProperty("ok").GetBoolean());
        Assert.Equal(2, recorded.GetProperty("units").GetInt32());
        Assert.Contains("### Unit 1: Settings", File.ReadAllText(ConvertedPath()));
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
        Assert.Equal("- [ ] Add the key.", first.GetProperty("body").GetString());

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

        var result = Call("revise", units: "[{\"title\":\"Replacement\",\"body\":\"- [ ] New work.\"}]", reason: "Scope changed.");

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
    public void Create_refuses_a_unit_with_no_steps()
    {
        var result = Call("create", title: "Repo management", units: "[{\"title\":\"Settings\",\"body\":\"Add the key.\"}]");

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Contains("steps", result.GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Implement_puts_each_units_own_steps_under_its_major_section_before_the_checklist()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var steps = File.ReadAllText(Path.Combine(_root, "docs", "plans", "implement-repo-management.md"));
        var heading = steps.IndexOf("## Unit 1: Settings", StringComparison.Ordinal);
        var ownStep = steps.IndexOf("- [ ] Add the key.", StringComparison.Ordinal);
        var checklist = steps.IndexOf("- [ ] Write the failing test", StringComparison.Ordinal);
        Assert.True(heading >= 0 && heading < ownStep && ownStep < checklist, steps);
    }

    [Fact]
    public void Plan_actions_commit_the_plan_file_to_the_repo_as_they_change_it()
    {
        InitRepo();

        Call("create", title: "Repo management", units: Units);
        Assert.Equal("Plan repo-management: create", Git("log", "-1", "--format=%s").Trim());

        Call("approve");
        Assert.Equal("Plan repo-management: approve", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal(string.Empty, Git("status", "--porcelain", "--", "docs/plans").Trim());
    }

    [Fact]
    public void Set_status_commits_each_unit_change_on_its_own()
    {
        InitRepo();
        Call("create", title: "Repo management", units: Units);
        Call("approve");
        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");
        var before = Git("rev-list", "--count", "HEAD").Trim();

        Call("set_status", unit: 1, status: "held", questions: true);
        Call("set_status", unit: 1, status: "pending");

        Assert.Equal((int.Parse(before) + 2).ToString(), Git("rev-list", "--count", "HEAD").Trim());
        Assert.Equal("Plan repo-management: unit 1 pending", Git("log", "-1", "--format=%s").Trim());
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
    public void Implement_uses_the_converted_plan_units_when_one_exists()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");
        Call("convert", findings: "### Unit 1: Converted settings\nStatus: pending\n\n- [ ] Converted step only.\n");

        var result = Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal(1, result.GetProperty("units").GetInt32());
        var text = File.ReadAllText(Path.Combine(_root, "docs", "plans", "implement-repo-management.md"));
        Assert.Contains("## Unit 1: Converted settings", text);
        Assert.Contains("- [ ] Converted step only.", text);
        Assert.DoesNotContain("## Unit 2: Registry", text);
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
        Assert.Contains("- [ ] Add the store.", text);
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
        Assert.Equal("- [ ] Add the key.", next.GetProperty("body").GetString());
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
        Assert.Equal(2, text.Split("- [ ] Merge the unit into the plan's branch").Length - 1);
        Assert.Equal(2, text.Split("- [ ] Commit the unit on the worktree branch.\n- [ ] Merge the unit into the plan's branch").Length - 1);
    }

    private const string Units4 = @"[{""title"":""Alpha"",""body"":""- [ ] Do alpha.""},{""title"":""Beta"",""body"":""- [ ] Do beta.""},{""title"":""Gamma"",""body"":""- [ ] Do gamma.""},{""title"":""Delta"",""body"":""- [ ] Do delta.""}]";
    private const string Diamond = @"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[1]},{""unit"":3,""dependsOn"":[1]},{""unit"":4,""dependsOn"":[2,3]}]";
    private const string NoDeps4 = @"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]}]";
    private const string NoDeps2 = @"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]}]";

    private string Text() => File.ReadAllText(PlanPath());

    /// <summary>The value of a unit's Depends line (after "Depends: "), or null when the unit has none.</summary>
    private static string? DependsLine(string text, int unit)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var header = Array.FindIndex(lines, line => line.StartsWith($"### Unit {unit}: ", StringComparison.Ordinal));
        for (var i = header + 1; header >= 0 && i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal) && !lines[i].StartsWith("### ", StringComparison.Ordinal); i++)
        {
            if (lines[i].StartsWith("Depends: ", StringComparison.Ordinal))
            {
                return lines[i]["Depends: ".Length..];
            }
        }

        return null;
    }

    private void ReviewUnits(int count)
    {
        for (var n = 1; n <= count; n++)
        {
            var reviewed = Call("review", unit: n, findings: "Checked: fine.");
            Assert.True(reviewed.GetProperty("ok").GetBoolean(), reviewed.ToString());
        }
    }

    private void AssertUnitLines(int unit, string status, string? depends)
    {
        var read = Call("read").GetProperty("units")[unit - 1];
        Assert.Equal(status, read.GetProperty("status").GetString());
        Assert.Equal(depends, DependsLine(Text(), unit));
    }

    private static int[] ReadyNumbers(JsonElement next) =>
        next.GetProperty("ready").EnumerateArray().Select(item => item.GetProperty("number").GetInt32()).ToArray();

    [Fact]
    public void The_concurrency_handoff_request_holds_every_unit_and_asks_for_dependsOn()
    {
        Call("create", title: "Repo management", units: Units);

        var review = Call("review");

        Assert.True(review.GetProperty("ok").GetBoolean());
        Assert.True(review.GetProperty("handoff").GetBoolean());
        var prompt = review.GetProperty("prompt").GetString();
        Assert.Contains("Settings", prompt);
        Assert.Contains("Add the key.", prompt);
        Assert.Contains("Registry", prompt);
        Assert.Contains("Add the store.", prompt);
        Assert.Contains("dependsOn", prompt);
        Assert.DoesNotContain("Depends: ", Text());
    }

    [Fact]
    public void The_concurrency_review_request_has_the_number_title_and_body_of_every_unit()
    {
        Call("create", title: "Repo management", units: Units4);

        var prompt = Call("review").GetProperty("prompt").GetString();

        Assert.Contains("Alpha", prompt);
        Assert.Contains("Do alpha.", prompt);
        Assert.Contains("Do gamma.", prompt);
        Assert.Contains("Do delta.", prompt);
    }

    [Fact]
    public void A_concurrency_reply_writes_a_Depends_line_per_unit_and_a_Concurrency_line()
    {
        Call("create", title: "Repo management", units: Units4);

        var result = Call("review", findings: Diamond);

        Assert.True(result.GetProperty("ok").GetBoolean());
        var text = Text();
        Assert.Equal("none", DependsLine(text, 1));
        Assert.Equal("1", DependsLine(text, 2));
        Assert.Equal("1", DependsLine(text, 3));
        Assert.Equal("2, 3", DependsLine(text, 4));
        Assert.Contains("\nConcurrency: ", text);
    }

    [Fact]
    public void Recording_a_concurrency_reply_again_replaces_the_Depends_lines()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);

        Call("review", findings: NoDeps4.Replace(@"""unit"":4,""dependsOn"":[]", @"""unit"":4,""dependsOn"":[1]"));

        var text = Text();
        Assert.Equal(4, text.Split("Depends: ").Length - 1);
        Assert.Equal("none", DependsLine(text, 2));
        Assert.Equal("1", DependsLine(text, 4));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData(@"{""unit"":1,""dependsOn"":[]}")]
    [InlineData(@"[{""unit"":1},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]},{""unit"":9,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[7]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[2]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[3]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[1]},{""unit"":4,""dependsOn"":[]}]")]
    [InlineData(@"[{""unit"":1,""dependsOn"":[""2""]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[]}]")]
    public void A_concurrency_reply_that_is_not_the_asked_json_or_breaks_a_rule_is_refused_and_writes_nothing(string reply)
    {
        Call("create", title: "Repo management", units: Units4);
        var before = Text();

        var result = Call("review", findings: reply);

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Equal(before, Text());
        Assert.DoesNotContain("Concurrency: ", Text());
    }

    [Fact]
    public void A_fenced_concurrency_reply_is_accepted()
    {
        Call("create", title: "Repo management", units: Units4);

        var result = Call("review", findings: "```json\n" + Diamond + "\n```");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal("2, 3", DependsLine(Text(), 4));
    }

    [Fact]
    public void Entries_for_done_units_are_ignored_and_get_no_Depends_line()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("set_status", unit: 1, status: "done");

        var result = Call("review", findings: @"[{""unit"":1,""dependsOn"":[]},{""unit"":2,""dependsOn"":[]},{""unit"":3,""dependsOn"":[]},{""unit"":4,""dependsOn"":[2,3]}]");

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Null(DependsLine(Text(), 1));
        Assert.Equal("none", DependsLine(Text(), 2));
    }

    [Fact]
    public void A_unit_review_after_the_concurrency_review_keeps_the_Depends_lines()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);

        ReviewUnits(1);

        Assert.Equal("none", DependsLine(Text(), 1));
        Assert.Equal("2, 3", DependsLine(Text(), 4));
    }

    [Fact]
    public void A_Depends_line_does_not_change_the_unit_review_so_start_is_still_allowed()
    {
        Call("create", title: "Repo management", units: Units4);
        ReviewUnits(1);
        Call("review", findings: Diamond);

        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_changed_body_makes_the_concurrency_reply_stale_and_the_plan_runs_in_order()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        File.WriteAllText(PlanPath(), Text().Replace("Do gamma.", "Do gamma and more."));

        var next = Call("next");

        Assert.False(next.GetProperty("concurrencyReviewed").GetBoolean());
        Assert.Equal(new[] { 1 }, ReadyNumbers(next));
    }

    [Fact]
    public void A_changed_title_also_makes_the_concurrency_reply_stale()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        File.WriteAllText(PlanPath(), Text().Replace("### Unit 2: Beta", "### Unit 2: Beta two"));

        Assert.False(Call("next").GetProperty("concurrencyReviewed").GetBoolean());
    }

    [Fact]
    public void Ready_is_every_pending_unit_whose_dependencies_are_done_as_the_diamond_finishes()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        ReviewUnits(4);

        Assert.Equal(new[] { 1 }, ReadyNumbers(Call("next")));
        Call("set_status", unit: 1, status: "in progress");
        Call("set_status", unit: 1, status: "done", commit: "c1");
        Assert.Equal(new[] { 2, 3 }, ReadyNumbers(Call("next")));
        Call("set_status", unit: 2, status: "in progress");
        Call("set_status", unit: 2, status: "done", commit: "c2");
        Assert.Equal(new[] { 3 }, ReadyNumbers(Call("next")));
        Call("set_status", unit: 3, status: "in progress");
        Call("set_status", unit: 3, status: "done", commit: "c3");
        Assert.Equal(new[] { 4 }, ReadyNumbers(Call("next")));
    }

    [Fact]
    public void Ready_is_capped_by_the_limit_and_by_the_units_already_running()
    {
        _tools = Tools("calling-ai", maxConcurrent: 2);
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: NoDeps4);
        ReviewUnits(4);

        Assert.Equal(new[] { 1, 2 }, ReadyNumbers(Call("next")));
        Call("set_status", unit: 1, status: "in progress");
        var next = Call("next");
        Assert.Equal(new[] { 2 }, ReadyNumbers(next));
        Assert.Equal(2, next.GetProperty("maxConcurrent").GetInt32());
        Call("set_status", unit: 2, status: "in progress");
        var full = Call("next");
        Assert.Empty(ReadyNumbers(full));
        Assert.False(full.GetProperty("blocked").GetBoolean());
    }

    [Fact]
    public void Without_a_concurrency_review_the_plan_runs_in_order_under_the_default_limit()
    {
        Call("create", title: "Repo management", units: Units4);

        var next = Call("next");

        Assert.False(next.GetProperty("concurrencyReviewed").GetBoolean());
        Assert.Equal(4, next.GetProperty("maxConcurrent").GetInt32());
        Assert.Equal(new[] { 1 }, ReadyNumbers(next));
        ReviewUnits(1);
        Call("set_status", unit: 1, status: "in progress");
        Call("set_status", unit: 1, status: "done", commit: "c1");
        Assert.Equal(new[] { 2 }, ReadyNumbers(Call("next")));
    }

    [Fact]
    public void A_held_dependency_blocks_its_dependents_and_reports_blocked()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        ReviewUnits(4);
        Call("set_status", unit: 1, status: "held");

        var next = Call("next");

        Assert.Empty(ReadyNumbers(next));
        Assert.True(next.GetProperty("blocked").GetBoolean());
        Assert.Equal(2, next.GetProperty("number").GetInt32());
    }

    [Fact]
    public void Set_status_in_progress_is_refused_at_the_limit_and_allowed_again_for_a_running_unit()
    {
        _tools = Tools("calling-ai", maxConcurrent: 1);
        Call("create", title: "Repo management", units: Units);
        Call("review", findings: NoDeps2);
        ReviewUnits(2);
        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());

        var refused = Call("set_status", unit: 2, status: "in progress");

        Assert.False(refused.GetProperty("ok").GetBoolean());
        Assert.Contains("running: 1", refused.GetProperty("error").GetString());
        Assert.Equal("pending", Call("read").GetProperty("units")[1].GetProperty("status").GetString());
        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Set_status_in_progress_is_refused_while_a_dependency_is_not_done_and_names_it()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        ReviewUnits(4);

        var refused = Call("set_status", unit: 2, status: "in progress");

        Assert.False(refused.GetProperty("ok").GetBoolean());
        Assert.Contains("depends on unit 1", refused.GetProperty("error").GetString());
        Assert.Equal("pending", Call("read").GetProperty("units")[1].GetProperty("status").GetString());
    }

    [Fact]
    public void Revise_is_refused_while_a_unit_runs()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        ReviewUnits(1);
        Call("set_status", unit: 1, status: "in progress");
        var before = Text();

        var result = Call("revise", units: "[{\"title\":\"Replacement\",\"body\":\"- [ ] New work.\"}]", reason: "Scope changed.");

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Equal(before, Text());
    }

    [Fact]
    public void Revise_drops_the_Depends_lines_and_the_Concurrency_line()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("review", findings: Diamond);
        ReviewUnits(1);
        Call("set_status", unit: 1, status: "done", commit: "c1");

        var result = Call("revise", units: "[{\"title\":\"Replacement\",\"body\":\"- [ ] New work.\"}]", reason: "Scope changed.");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var text = Text();
        Assert.DoesNotContain("Depends: ", text);
        Assert.DoesNotContain("Concurrency: ", text);
        Assert.Contains("Status: done", text);
        Assert.Contains("Change: Scope changed.", text);
    }

    [Fact]
    public void Implement_returns_whether_the_concurrency_is_reviewed_and_the_limit()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("approve");

        var result = Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.False(result.GetProperty("concurrencyReviewed").GetBoolean());
        Assert.Equal(4, result.GetProperty("maxConcurrent").GetInt32());
    }

    [Fact]
    public void Implement_reports_a_recorded_concurrency_review()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("approve");
        Call("review", findings: Diamond);

        var result = Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.True(result.GetProperty("concurrencyReviewed").GetBoolean());
    }

    [Fact]
    public void The_whole_life_of_a_plan_with_a_concurrency_review_reads_back_at_every_step()
    {
        Call("create", title: "Repo management", units: Units4);
        var handoff = Call("review");
        Assert.True(handoff.GetProperty("handoff").GetBoolean());
        Assert.DoesNotContain("Depends: ", Text());

        Assert.True(Call("review", findings: Diamond).GetProperty("ok").GetBoolean());
        AssertUnitLines(1, "pending", "none");
        AssertUnitLines(4, "pending", "2, 3");

        ReviewUnits(4);
        Assert.Equal(4, Text().Split("Review: model=sonnet").Length - 1);
        AssertUnitLines(2, "pending", "1");
        AssertUnitLines(3, "pending", "1");

        Assert.True(Call("set_status", unit: 1, status: "in progress").GetProperty("ok").GetBoolean());
        AssertUnitLines(1, "in progress", "none");

        Assert.True(Call("set_status", unit: 1, status: "done", commit: "abc123").GetProperty("ok").GetBoolean());
        AssertUnitLines(1, "done", "none");
        Assert.Contains("Commit: abc123", Text());
        Assert.Equal(4, Text().Split("Review: model=sonnet").Length - 1);

        var next = Call("next");
        Assert.Equal(new[] { 2, 3 }, ReadyNumbers(next));
        Assert.True(next.GetProperty("concurrencyReviewed").GetBoolean());

        Assert.True(Call("review", unit: 4, findings: "Checked again.").GetProperty("ok").GetBoolean());
        AssertUnitLines(1, "done", "none");
        AssertUnitLines(4, "pending", "2, 3");
        Assert.Contains("Commit: abc123", Text());

        Assert.True(Call("set_status", unit: 2, status: "in progress", questions: true).GetProperty("ok").GetBoolean());
        Assert.True(Call("read").GetProperty("units")[1].GetProperty("questions").GetBoolean());
        AssertUnitLines(2, "in progress", "1");

        Assert.True(Call("set_status", unit: 2, status: "done", commit: "def456", questions: false).GetProperty("ok").GetBoolean());
        Assert.False(Call("read").GetProperty("units")[1].GetProperty("questions").GetBoolean());
        AssertUnitLines(2, "done", "1");
        Assert.Contains("Commit: def456", Text());

        Assert.True(Call("set_status", unit: 3, status: "in progress").GetProperty("ok").GetBoolean());
        Assert.True(Call("set_status", unit: 3, status: "done", commit: "ghi789").GetProperty("ok").GetBoolean());
        Assert.Equal(new[] { 4 }, ReadyNumbers(Call("next")));

        Assert.True(Call("set_status", unit: 4, status: "in progress").GetProperty("ok").GetBoolean());
        Assert.True(Call("set_status", unit: 4, status: "done", commit: "jkl012").GetProperty("ok").GetBoolean());
        AssertUnitLines(1, "done", "none");
        AssertUnitLines(2, "done", "1");
        AssertUnitLines(3, "done", "1");
        AssertUnitLines(4, "done", "2, 3");
        Assert.Contains("State: done", Text());
        Assert.Equal(4, Text().Split("Review: model=sonnet").Length - 1);
    }

    private static string HeaderOf(string text) => text[..text.IndexOf("## Units", StringComparison.Ordinal)];

    private string StepsText() => File.ReadAllText(Path.Combine(_root, "docs", "plans", "implement-repo-management.md"));

    private void AssertLfOnly()
    {
        Assert.DoesNotContain("\r", Text());
        if (File.Exists(Path.Combine(_root, "docs", "plans", "implement-repo-management.md")))
        {
            Assert.DoesNotContain("\r", StepsText());
        }
    }

    [Fact]
    public void Body_lines_that_look_like_header_lines_are_left_alone_through_a_concurrency_review_and_implement()
    {
        var units = JsonSerializer.Serialize(new[]
        {
            new { title = "Settings", body = "- [ ] Add the key.\nBranch: body-branch\nWorktree: body-worktree\nState: body-state\nConcurrency: body-hash" },
            new { title = "Registry", body = "- [ ] Add the store." },
        });
        Call("create", title: "Repo management", units: units);
        Call("approve");

        Assert.True(Call("review", findings: NoDeps2).GetProperty("ok").GetBoolean());
        Assert.True(Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo").GetProperty("ok").GetBoolean());

        var text = Text();
        Assert.Contains("\nBranch: body-branch\nWorktree: body-worktree\nState: body-state\nConcurrency: body-hash\n", text);
        var header = HeaderOf(text);
        Assert.Contains("\nState: implementing\n", header);
        Assert.Contains("\nWorktree: F:\\wt\\repo\n", header);
        Assert.Contains("\nBranch: feat/repo\n", header);
        Assert.Contains("\nConcurrency: ", header);
    }

    [Fact]
    public void Revise_keeps_a_Depends_line_in_the_body_of_a_kept_unit()
    {
        var units = JsonSerializer.Serialize(new[]
        {
            new { title = "Settings", body = "- [ ] Check the cache.\nDepends: the cache is warm." },
            new { title = "Registry", body = "- [ ] Add the store." },
        });
        Call("create", title: "Repo management", units: units);
        Call("set_status", unit: 1, status: "done");

        Call("revise", units: "[{\"title\":\"Replacement\",\"body\":\"- [ ] New work.\"}]", reason: "Scope changed.");

        Assert.Contains("Depends: the cache is warm.", Text());
    }

    [Fact]
    public void Implement_keeps_body_lines_that_start_like_status_lines()
    {
        var body = "- [ ] Keep the body.\nStatus: keep this\nReview: keep this\nAfter review.\nCommit: keep this\nQuestions: keep this\nDepends: keep this";
        Call("create", title: "Repo management", units: JsonSerializer.Serialize(new[] { new { title = "Settings", body } }));
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var steps = StepsText();
        foreach (var line in body.Split('\n'))
        {
            Assert.Contains(line, steps);
        }
    }

    [Fact]
    public void Plan_and_steps_files_have_LF_line_endings_after_every_action()
    {
        Call("create", title: "Repo management", units: Units4);
        AssertLfOnly();
        Call("approve");
        AssertLfOnly();
        Call("review", findings: Diamond);
        AssertLfOnly();
        ReviewUnits(4);
        AssertLfOnly();
        Call("set_status", unit: 1, status: "in progress");
        Call("set_status", unit: 1, status: "done", commit: "c1");
        AssertLfOnly();
        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");
        AssertLfOnly();
        Call("revise", units: "[{\"title\":\"Replacement\",\"body\":\"- [ ] New work.\"}]", reason: "Scope changed.");
        AssertLfOnly();
    }

    [Fact]
    public void A_plan_saved_with_CRLF_line_endings_still_reads_and_sets_status()
    {
        Call("create", title: "Repo management", units: Units);
        File.WriteAllText(PlanPath(), Text().Replace("\n", "\r\n"));

        Assert.Equal(2, Call("read").GetProperty("units").GetArrayLength());
        Assert.True(Call("set_status", unit: 1, status: "done").GetProperty("ok").GetBoolean());
        Assert.Equal("done", Call("read").GetProperty("units")[0].GetProperty("status").GetString());
    }

    [Fact]
    public void The_concurrency_request_marks_the_done_units()
    {
        Call("create", title: "Repo management", units: Units4);
        Call("set_status", unit: 1, status: "done");

        var prompt = Call("review").GetProperty("prompt").GetString();

        Assert.Contains("Unit 1 (done): Alpha", prompt);
        Assert.Contains("Unit 2: Beta", prompt);
        Assert.DoesNotContain("Unit 2 (done)", prompt);
    }

    [Fact]
    public void The_steps_file_names_the_AiDevHelpers_tools_and_the_preferred_IDE_after_the_branch_line()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.Contains("Branch: feat/repo\n\nUse the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).\n", StepsText());
    }

    [Fact]
    public void The_steps_have_a_quality_step_before_verify_and_verify_runs_the_lite_gate()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.Contains("- [ ] Implement until the test passes.\n- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.\n- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.\n", StepsText());
    }

    [Fact]
    public void The_merge_step_merges_into_the_plan_branch_and_the_main_checkout_branch_and_pushes_both()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        Assert.Contains("- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.", StepsText());
    }

    [Fact]
    public void The_steps_file_says_once_when_to_build_and_how_little()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var steps = StepsText();
        const string Rule = "Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.";
        Assert.Equal(2, steps.Split(Rule).Length);
        Assert.True(steps.IndexOf(Rule, StringComparison.Ordinal) < steps.IndexOf("## Unit 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_unit_builds_the_main_checkout_after_the_merge_and_then_cleans_up()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        const string Build = "- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.";
        const string CleanUp = "- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.";
        foreach (var unit in StepsText().Split("## Unit ").Skip(1))
        {
            var merge = unit.IndexOf("- [ ] Merge the unit into the plan's branch", StringComparison.Ordinal);
            var built = unit.IndexOf(Build, StringComparison.Ordinal);
            Assert.True(merge >= 0 && built > merge && unit.IndexOf(CleanUp, StringComparison.Ordinal) > built, unit);
        }
    }

    [Fact]
    public void Each_unit_merges_its_changed_submodules_before_its_own_commit()
    {
        Call("create", title: "Repo management", units: Units);
        Call("approve");

        Call("implement", worktree: "F:\\wt\\repo", branch: "feat/repo");

        var steps = StepsText();
        const string Submodules = "- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.";
        Assert.Equal(steps.Split("## Unit ").Length - 1, steps.Split(Submodules).Length - 1);
        Assert.True(steps.IndexOf(Submodules, StringComparison.Ordinal) < steps.IndexOf("- [ ] Commit the unit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Review_without_a_unit_is_refused_and_changes_nothing()
    {
        Call("create", title: "Repo management", units: Units);
        var before = File.ReadAllText(PlanPath());

        var reply = JsonDocument.Parse(await _tools.Plan(_root, "review", "repo-management", findings: "[{\"unit\":1,\"dependsOn\":[]},{\"unit\":2,\"dependsOn\":[]}]")).RootElement;

        Assert.False(reply.GetProperty("ok").GetBoolean());
        Assert.Contains("unit 0", reply.GetProperty("error").GetString());
        Assert.Equal(before, File.ReadAllText(PlanPath()));
    }

    [Fact]
    public void The_limit_refusal_says_what_to_do_next()
    {
        _tools = Tools("calling-ai", maxConcurrent: 1);
        Call("create", title: "Repo management", units: Units);
        Call("review", findings: "[{\"unit\":1,\"dependsOn\":[]},{\"unit\":2,\"dependsOn\":[]}]");
        Call("review", unit: 1, findings: "Fine.");
        Call("review", unit: 2, findings: "Fine.");
        Call("set_status", unit: 1, status: "in progress");

        var refused = Call("set_status", unit: 2, status: "in progress");

        Assert.Contains("Finish a running unit first", refused.GetProperty("error").GetString());
    }

    [Fact]
    public void The_dependency_refusal_says_what_to_do_next()
    {
        Call("create", title: "Repo management", units: Units);
        Call("review", unit: 2, findings: "Fine.");

        var refused = Call("set_status", unit: 2, status: "in progress");

        Assert.Contains("Finish unit 1 first", refused.GetProperty("error").GetString());
        Assert.Contains("review with unit 0", refused.GetProperty("error").GetString());
    }

    [Fact]
    public void The_tool_description_names_every_action_and_stays_short()
    {
        var method = typeof(PlanTools).GetMethod(nameof(PlanTools.Plan))!;
        var description = method.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false).Cast<System.ComponentModel.DescriptionAttribute>().Single().Description;

        Assert.All(
            new[] { "create", "read", "approve", "review", "implement", "next", "set_status", "consult", "revise", "archive" },
            action => Assert.Contains("\n- " + action + ": ", description));
        Assert.True(description.Length <= 1800, $"The description has {description.Length} characters.");
    }
}
