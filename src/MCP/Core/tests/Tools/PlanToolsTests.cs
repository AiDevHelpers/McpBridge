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

    private JsonElement Call(string action, string name = "repo-management", string? title = null, string? units = null, int unit = 0, string? status = null, string? findings = null)
    {
        var json = _tools.Plan(_root, action, name, title, units, unit, status, findings).GetAwaiter().GetResult();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static PlanTools Tools(string difficultType)
    {
        var models = new ModelServerOptions();
        models.ModelTypes["hard"] = new ModelTypeSetting { Target = "router", Model = "qwen" };
        return new PlanTools(Options.Create(new CodeWorkOptions { DifficultModelType = difficultType }), Options.Create(models));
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
}