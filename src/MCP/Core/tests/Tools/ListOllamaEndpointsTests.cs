using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class ListOllamaEndpointsTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "ollama-endpoints-" + Guid.NewGuid().ToString("N"));

    public ListOllamaEndpointsTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_repo, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a temp folder left behind is harmless.
        }
    }

    private void WriteRepoConfig(string json) =>
        File.WriteAllText(Path.Combine(_repo, ".aidevhelpers", "config.json"), json);

    // The global file lives under the temp repo and is never written, so the machine's own config cannot change the result.
    private ModelServerTools Tools() => new(Options.Create(new ModelServerOptions()), Path.Combine(_repo, "global-config.json"));

    [Fact(Timeout = 60000)]
    public async Task An_unreachable_endpoint_is_probed_and_reported_unhealthy()
    {
        WriteRepoConfig("""{"ollama.endpoints":[{"name":"down","url":"http://127.0.0.1:1","primary":true}]}""");

        using var doc = JsonDocument.Parse(await Tools().ListOllamaEndpoints(projectPath: _repo));
        var root = doc.RootElement;

        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal("failover", root.GetProperty("strategy").GetString());
        var endpoint = root.GetProperty("endpoints")[0];
        Assert.Equal("down", endpoint.GetProperty("name").GetString());
        Assert.False(endpoint.GetProperty("healthy").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task An_unknown_strategy_is_refused()
    {
        WriteRepoConfig("""{"ollama.strategy":"sideways"}""");

        using var doc = JsonDocument.Parse(await Tools().ListOllamaEndpoints(projectPath: _repo));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }
}
