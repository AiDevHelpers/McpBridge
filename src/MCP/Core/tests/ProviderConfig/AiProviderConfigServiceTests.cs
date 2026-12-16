using System.Text.Json.Nodes;
using AiDevHelpers.MCP.Core.ProviderConfig;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.ProviderConfig;

[Collection("AiProviderConfig")]
public sealed class AiProviderConfigServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "provider-config-tests", Guid.NewGuid().ToString("N"));
    private readonly ProviderPaths _paths;

    public AiProviderConfigServiceTests()
    {
        _paths = new ProviderPaths(Path.Combine(_root, "home"), Path.Combine(_root, "appdata"));
        Directory.CreateDirectory(_paths.Home);
        Directory.CreateDirectory(_paths.AppData);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string CopilotConfig => _paths.ConfigPath(ProviderType.VsCodeCopilot);

    private void InstallVsCode()
    {
        Directory.CreateDirectory(Path.Combine(_paths.AppData, "Code", "User"));
    }

    private static AiProviderConfigService Service(ProviderPaths paths) => new(paths);

    [Fact(Timeout = 60000)]
    public async Task Update_adds_the_entry_and_keeps_other_servers()
    {
        InstallVsCode();
        Directory.CreateDirectory(Path.GetDirectoryName(CopilotConfig)!);
        File.WriteAllText(CopilotConfig, """{ "servers": { "other": { "url": "http://example/mcp" } } }""");

        var results = await Service(_paths).UpdateAllProvidersAsync(5058, "aidevhelpers");

        var copilot = results.Single(r => r.Provider == ProviderType.VsCodeCopilot);
        Assert.True(copilot.Success);
        Assert.False(copilot.WasAlreadyConfigured);
        var root = JsonNode.Parse(File.ReadAllText(CopilotConfig))!.AsObject();
        var servers = root["servers"]!.AsObject();
        Assert.Equal("http://example/mcp", servers["other"]!["url"]!.GetValue<string>());
        Assert.Equal("http://localhost:5058/mcp", servers["aidevhelpers"]!["url"]!.GetValue<string>());
        Assert.Equal("http", servers["aidevhelpers"]!["type"]!.GetValue<string>());
    }

    [Fact(Timeout = 60000)]
    public async Task Update_skips_clients_that_are_not_installed()
    {
        InstallVsCode();

        var results = await Service(_paths).UpdateAllProvidersAsync(5058, "aidevhelpers");

        Assert.DoesNotContain(results, r => r.Provider == ProviderType.Cursor);
        Assert.False(File.Exists(_paths.ConfigPath(ProviderType.Cursor)));
    }

    [Fact(Timeout = 60000)]
    public async Task Second_update_reports_already_configured()
    {
        InstallVsCode();
        var service = Service(_paths);
        await service.UpdateAllProvidersAsync(5058, "aidevhelpers");

        var results = await service.UpdateAllProvidersAsync(5058, "aidevhelpers");

        Assert.True(results.Single(r => r.Provider == ProviderType.VsCodeCopilot).WasAlreadyConfigured);
    }

    [Fact(Timeout = 60000)]
    public async Task File_with_comments_is_refused_and_left_unchanged()
    {
        InstallVsCode();
        Directory.CreateDirectory(Path.GetDirectoryName(CopilotConfig)!);
        const string original = "{\n  // user comment\n  \"servers\": {}\n}\n";
        File.WriteAllText(CopilotConfig, original);

        var results = await Service(_paths).UpdateAllProvidersAsync(5058, "aidevhelpers");

        var copilot = results.Single(r => r.Provider == ProviderType.VsCodeCopilot);
        Assert.False(copilot.Success);
        Assert.Equal("comments-or-trailing-commas", copilot.FailureReason);
        Assert.Equal(original, File.ReadAllText(CopilotConfig));
    }
}
