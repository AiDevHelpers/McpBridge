using AiDevHelpers.Helpers.ModelServerHelper;

using System.Net;
using System.Text;

using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class ModelServerCodeWorkModelTests
{
    /// <summary>Answers by path with canned JSON and records each request, like the ModelServerHelper FakeHandler.</summary>
    private sealed class FakeHandler(Dictionary<string, string> responses) : HttpMessageHandler
    {
        public List<(string Path, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            string path = request.RequestUri!.AbsolutePath;
            Requests.Add((path, body));

            if (!responses.TryGetValue(path, out string? json))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private static (ModelServerCodeWorkModel Model, FakeHandler Handler) Create(Dictionary<string, string> responses)
    {
        FakeHandler handler = new(responses);
        ModelServerClient client = new(new HttpClient(handler), new Uri("http://localhost:11434"), TimeProvider.System, TimeSpan.FromSeconds(5));
        return (new ModelServerCodeWorkModel(client), handler);
    }

    [Fact]
    public async Task NoModelsInstalled_ReturnsNull()
    {
        (ModelServerCodeWorkModel model, FakeHandler handler) = Create(new Dictionary<string, string>
        {
            ["/api/tags"] = """{"models":[]}""",
            ["/api/ps"] = """{"models":[]}"""
        });

        string? reply = await model.CallModelAsync(CodeWorkModelRole.Planner, "SYS", "PROMPT", CancellationToken.None);

        Assert.Null(reply);
        Assert.DoesNotContain(handler.Requests, r => r.Path == "/api/generate");
    }

    [Fact]
    public async Task PicksModelThenGenerates_PassesSystemAndPrompt()
    {
        (ModelServerCodeWorkModel model, FakeHandler handler) = Create(new Dictionary<string, string>
        {
            ["/api/tags"] = """{"models":[{"name":"m1"}]}""",
            ["/api/ps"] = """{"models":[]}""",
            ["/api/generate"] = """{"response":"hi"}"""
        });

        string? reply = await model.CallModelAsync(CodeWorkModelRole.Planner, "SYS", "PROMPT", CancellationToken.None);

        Assert.Equal("hi", reply);
        (string _, string body) = Assert.Single(handler.Requests, r => r.Path == "/api/generate");
        Assert.Contains("\"model\":\"m1\"", body, StringComparison.Ordinal);
        Assert.Contains("\"system\":\"SYS\"", body, StringComparison.Ordinal);
        Assert.Contains("\"prompt\":\"PROMPT\"", body, StringComparison.Ordinal);
    }
}
