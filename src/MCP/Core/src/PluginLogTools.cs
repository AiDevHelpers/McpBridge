using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Helpers.LogHelper.Models;
using AiDevHelpers.Helpers.LogHelper.Services;
using AiDevHelpers.Helpers.LogHelper.Sources;
using AiDevHelpers.Helpers.LogSink;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Reads what plugins logged.</summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class PluginLogTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Read a plugin's log. Without plugin, lists the plugins that have one. view: summary (default), traces or ignored. " +
                 "Pass the returned cursor as since to read only what is new.")]
    public static Task<string> PluginLog(
        [Description("Plugin id, for example acme.notes; leave out to list")] string? plugin = null,
        [Description("summary, traces or ignored")] string view = "summary",
        [Description("Cursor from an earlier call")] string? since = null,
        [Description("Most tokens to return")] int maxTokens = 1500,
        CancellationToken cancellationToken = default) =>
        ReadAsync(Path.Combine(LogFolders.Default, "plugins"), plugin, view, since, maxTokens, cancellationToken);

    internal static async Task<string> ReadAsync(string root, string? plugin, string view, string? since, int maxTokens, CancellationToken cancellationToken)
    {
        var options = new LogHelperOptions { AllowedRoots = [root] };
        var provider = new PluginLogSourceProvider(root, options);
        if (string.IsNullOrWhiteSpace(plugin))
        {
            var channels = await provider.ListChannelsAsync(cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Serialize(new { ok = true, plugins = channels.Select(c => new { id = c.Id.Name, bytes = c.SizeBytes }) });
        }

        try
        {
            var result = await new LogService([provider], options).QueryAsync(
                new LogQueryRequest(new ChannelId(null, provider.Scheme, plugin), null, view, since, 0, maxTokens),
                new LogRequestContext("mcp"),
                cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Serialize(new { ok = result.Ok, error = result.Error, text = result.Text, cursor = result.NextCursor, truncated = result.Truncated });
        }
        catch (ArgumentException ex)
        {
            return JsonSerializer.Serialize(new { ok = false, error = ex.Message });
        }
    }
}
