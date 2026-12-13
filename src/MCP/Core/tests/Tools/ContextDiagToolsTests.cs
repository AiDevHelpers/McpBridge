using System.Text.Json;
using AiDevHelpers.MCP.Core;
using AiDevHelpers.MCP.Core.ProviderConfig;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

[Collection("ContextDiagTools")]
public sealed class ContextDiagToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "context-diag-tests", Guid.NewGuid().ToString("N"));

    public ContextDiagToolsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string PreferencesPath => Path.Combine(_root, ".aidevhelpers", "preferences.json");

    [Fact(Timeout = 60000)]
    public async Task Register_providers_writes_the_entry_for_an_installed_client()
    {
        var paths = new ProviderPaths(Path.Combine(_root, "home"), Path.Combine(_root, "appdata"));
        Directory.CreateDirectory(Path.Combine(paths.AppData, "Code", "User"));
        ContextDiagTools.ProviderFactory = () => new AiProviderConfigService(paths);
        try
        {
            string text = await new ContextDiagTools().RegisterMcpProviders(port: 5058);

            using var doc = JsonDocument.Parse(text);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("http://localhost:5058/mcp", doc.RootElement.GetProperty("endpoint").GetString());
            Assert.Equal(1, doc.RootElement.GetProperty("updated").GetInt32());
        }
        finally
        {
            ContextDiagTools.ProviderFactory = null;
        }
    }

    [Fact(Timeout = 60000)]
    public async Task Set_agent_preference_writes_the_given_fields_to_preferences_file()
    {
        string text = await new ContextDiagTools().SetAgentPreference(
            "Copilot", preferFullFileContent: true, maxFileSizeTokens: 2000, workspaceRoot: _root);

        using var result = JsonDocument.Parse(text);
        Assert.True(result.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(File.Exists(PreferencesPath));
        string stored = File.ReadAllText(PreferencesPath);
        Assert.Contains("Copilot", stored);
        Assert.Contains("2000", stored);
    }

    [Fact(Timeout = 60000)]
    public async Task Set_agent_preference_keeps_fields_it_was_not_given()
    {
        var tools = new ContextDiagTools();
        await tools.SetAgentPreference("Copilot", preferFullFileContent: true, workspaceRoot: _root);
        await tools.SetAgentPreference("Copilot", splitLargeFiles: true, workspaceRoot: _root);

        using var doc = JsonDocument.Parse(File.ReadAllText(PreferencesPath));
        var copilot = doc.RootElement.GetProperty("agents").GetProperty("Copilot");
        Assert.True(copilot.GetProperty("preferFullFileContent").GetBoolean());
        Assert.True(copilot.GetProperty("splitLargeFiles").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task Set_agent_preference_without_an_existing_workspace_is_rejected()
    {
        string text = await new ContextDiagTools().SetAgentPreference("Copilot", preferFullFileContent: true, workspaceRoot: null);

        using var result = JsonDocument.Parse(text);
        Assert.False(result.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(PreferencesPath));
    }
}
