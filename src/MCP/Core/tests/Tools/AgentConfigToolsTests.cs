using System.Net;
using System.Text;
using System.Text.Json;
using AiDevHelpers.MCP.Core;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

[Collection("AgentConfigTools")]
public sealed class AgentConfigToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "agent-config-tests", Guid.NewGuid().ToString("N"));

    public AgentConfigToolsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        AgentConfigTools.HttpFactory = null;
        AgentConfigTools.TestModelCall = null;
        Directory.Delete(_root, recursive: true);
    }

    private sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static void Use(Func<HttpRequestMessage, string, HttpResponseMessage> respond) =>
        AgentConfigTools.HttpFactory = () => new HttpClient(new Handler(respond)) { BaseAddress = new Uri("http://localhost:11435") };

    private static AgentConfigTools Tools() => new(Options.Create(new ModelServerOptions()));

    [Fact(Timeout = 60000)]
    public async Task Test_without_confirmation_asks_the_setup_questions_and_runs_nothing()
    {
        int calls = 0;
        AgentConfigTools.TestModelCall = (_, _) =>
        {
            calls++;
            return Task.FromResult("reply");
        };

        string text = await Tools().AgentConfig("test", workspaceRoot: _root);

        Assert.Contains("confirmed", text);
        Assert.Equal(0, calls);
    }

    [Fact(Timeout = 60000)]
    public async Task Confirmed_test_scores_workspace_cases_and_reports_pass_rate()
    {
        File.WriteAllText(Path.Combine(_root, "Calc.cs"), """
            public sealed class Calc
            {
                public int Add(int a, int b)
                {
                    int total = a + b;
                    return total;
                }
            }
            """);
        int calls = 0;
        AgentConfigTools.TestModelCall = (_, _) =>
        {
            calls++;
            return Task.FromResult("Add checks for null and exception issues.");
        };

        string report = await Tools().AgentConfig("test", confirmed: true, workspaceRoot: _root);

        Assert.True(calls > 0);
        Assert.Contains("Pass rate", report);
        Assert.Contains("Calc.cs", report);
    }

    [Fact(Timeout = 60000)]
    public async Task Confirmed_test_with_no_source_files_says_no_cases()
    {
        AgentConfigTools.TestModelCall = (_, _) => Task.FromResult("unused");

        string text = await Tools().AgentConfig("test", confirmed: true, workspaceRoot: _root);

        Assert.Contains("No test cases", text);
    }

    [Fact(Timeout = 60000)]
    public async Task Get_returns_agents_section_from_admin_config()
    {
        Use((req, _) => req.RequestUri!.AbsolutePath == "/admin/config"
            ? Json("{\"agents\":{\"code\":{\"systemPrompt\":\"be exact\",\"temperature\":0.2}}}")
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        using var doc = JsonDocument.Parse(await Tools().AgentConfig("get"));
        var root = doc.RootElement;

        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Contains("be exact", root.GetProperty("config").GetRawText());
    }

    [Fact(Timeout = 60000)]
    public async Task Update_posts_the_setting_to_admin_config()
    {
        string? sentSetting = null;
        string? sentValue = null;
        Use((req, body) =>
        {
            if (req.RequestUri!.AbsolutePath != "/admin/config" || req.Method != HttpMethod.Post)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            using var doc = JsonDocument.Parse(body);
            sentSetting = doc.RootElement.GetProperty("setting").GetString();
            sentValue = doc.RootElement.GetProperty("value").GetRawText();
            return Json("{\"success\":true}");
        });

        using var result = JsonDocument.Parse(await Tools().AgentConfig("update", agentType: "code", temperature: 0.3));

        Assert.True(result.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("agents.code.temperature", sentSetting);
        Assert.Equal("0.3", sentValue);
    }

    [Fact(Timeout = 60000)]
    public async Task Update_without_agent_type_is_rejected()
    {
        Use((_, _) => Json("{\"success\":true}"));

        using var doc = JsonDocument.Parse(await Tools().AgentConfig("update", systemPrompt: "x"));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task Save_stages_proposals_in_the_workspace_folder()
    {
        string proposals = """{"code":{"systemPrompt":"proposed","temperature":0.1,"topP":0.9}}""";

        using var doc = JsonDocument.Parse(await Tools().AgentConfig("save", proposalsJson: proposals, workspaceRoot: _root));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        string path = Path.Combine(_root, ".aidevhelpers", "agent-prompts.json");
        Assert.True(File.Exists(path));
        Assert.Contains("proposed", File.ReadAllText(path));
    }
}
