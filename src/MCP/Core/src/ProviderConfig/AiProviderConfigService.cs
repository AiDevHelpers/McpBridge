using System.Text.Json.Nodes;

namespace AiDevHelpers.MCP.Core.ProviderConfig;

/// <summary>
/// Writes this server's MCP entry into the config of each installed AI client. Only clients that are present are touched,
/// every JSON write goes through <see cref="JsonConfigEditor"/>, and nothing runs on its own: the
/// <c>register_mcp_providers</c> tool calls it on request.
/// </summary>
internal sealed class AiProviderConfigService(ProviderPaths paths)
{
    private static readonly ProviderType[] Providers =
    [
        ProviderType.VsCodeCopilot, ProviderType.ClaudeCode, ProviderType.Cursor, ProviderType.Continue,
        ProviderType.Cline, ProviderType.Sixth, ProviderType.ClaudeDesktop,
    ];

    /// <summary>Every supported client with its config path and whether it is installed here.</summary>
    public IReadOnlyList<DetectedProvider> DetectProviders() =>
        Providers.Select(t => new DetectedProvider(t, DisplayName(t), paths.ConfigPath(t), paths.IsInstalled(t))).ToList();

    /// <summary>Writes the entry into every installed client. Clients that are not installed are skipped.</summary>
    public Task<IReadOnlyList<ConfigUpdateResult>> UpdateAllProvidersAsync(int mcpPort, string serverKey, CancellationToken ct = default)
    {
        List<ConfigUpdateResult> results = [];
        foreach (DetectedProvider provider in DetectProviders().Where(p => p.IsInstalled))
        {
            ct.ThrowIfCancellationRequested();
            results.Add(Update(provider.Type, mcpPort, serverKey));
        }

        return Task.FromResult<IReadOnlyList<ConfigUpdateResult>>(results);
    }

    private ConfigUpdateResult Update(ProviderType type, int port, string serverKey)
    {
        string path = paths.ConfigPath(type);
        if (type == ProviderType.ClaudeDesktop)
        {
            // Claude Desktop launches local servers; an http endpoint is added as a custom connector, not in this file.
            return Result(type, path, new EditOutcome(false, false, false, Strings.Get("ProviderClaudeDesktopUnsupported"), ConfigFailure.Unsupported));
        }

        if (!paths.IsInstalled(type))
        {
            return Result(type, path, new EditOutcome(false, false, false, Strings.Format("ProviderNotInstalled", DisplayName(type)), ConfigFailure.NotInstalled));
        }

        string url = $"http://localhost:{port}/mcp";
        EditOutcome outcome = type == ProviderType.Continue
            ? WriteContinue(path, serverKey, url)
            : JsonConfigEditor.Upsert(path, RootKey(type), serverKey, Entry(type, url), createIfMissing: type != ProviderType.ClaudeCode);

        return Result(type, path, outcome);
    }

    private static ConfigUpdateResult Result(ProviderType type, string path, EditOutcome outcome) => new(
        type, outcome.Ok, outcome.AlreadyConfigured, outcome.Message, path, outcome.FailureReason);

    private static string RootKey(ProviderType type) => type == ProviderType.VsCodeCopilot ? "servers" : "mcpServers";

    private static JsonObject Entry(ProviderType type, string url)
    {
        JsonObject entry = [];
        switch (type)
        {
            case ProviderType.VsCodeCopilot:
            case ProviderType.ClaudeCode:
                entry["type"] = "http";
                entry["url"] = url;
                break;
            case ProviderType.Cline:
                entry["type"] = "streamableHttp";
                entry["url"] = url;
                break;
            default:
                entry["url"] = url;
                break;
        }

        if (type is ProviderType.Cline or ProviderType.Sixth)
        {
            entry["disabled"] = false;
        }

        return entry;
    }

    // Continue reads every file in ~/.continue/mcpServers, so this server gets a file of its own: no merging with the
    // user's config.yaml, which removes the format and concurrent-edit problems for this client.
    private static EditOutcome WriteContinue(string path, string serverKey, string url)
    {
        string content = Strings.Format("ContinueConfigTemplate", serverKey, url);
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).ReplaceLineEndings("\n") == content)
            {
                return new EditOutcome(true, AlreadyConfigured: true, Created: false, Strings.Format("ConfigAlreadyConfigured", path));
            }

            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            bool existed = File.Exists(path);
            string temp = path + ".aidevhelpers-tmp-" + Guid.NewGuid().ToString("N")[..8];
            File.WriteAllText(temp, content, new System.Text.UTF8Encoding(false));
            if (existed)
            {
                File.Replace(temp, path, path + ".bak");
            }
            else
            {
                File.Move(temp, path);
            }

            return new EditOutcome(true, AlreadyConfigured: false, Created: !existed, Strings.Format(existed ? "ConfigUpdated" : "ConfigCreated", path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new EditOutcome(false, false, false, Strings.Format("ConfigWriteFailed", path, ex.Message), ConfigFailure.Locked);
        }
    }

    private static string DisplayName(ProviderType type) => Strings.Get(type switch
    {
        ProviderType.VsCodeCopilot => "ProviderNameVsCodeCopilot",
        ProviderType.ClaudeDesktop => "ProviderNameClaudeDesktop",
        ProviderType.ClaudeCode => "ProviderNameClaudeCode",
        ProviderType.Continue => "ProviderNameContinue",
        ProviderType.Cursor => "ProviderNameCursor",
        ProviderType.Cline => "ProviderNameCline",
        _ => "ProviderNameSixth",
    });
}
