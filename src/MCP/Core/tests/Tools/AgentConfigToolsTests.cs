using System.Net;
using System.Text;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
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

    private static AgentConfigTools Tools() => new();

    [Fact]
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

    [Fact]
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

    [Fact]
    public async Task Update_without_agent_type_is_rejected()
    {
        Use((_, _) => Json("{\"success\":true}"));

        using var doc = JsonDocument.Parse(await Tools().AgentConfig("update", systemPrompt: "x"));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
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
