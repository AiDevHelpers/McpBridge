using System.Text.Json;
using AiDevHelpers.Common;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>One plugin's buttons: the Invoke actions plugin.xml declares and the code that runs them.</summary>
public sealed record PluginActionTarget(
    string PluginId, IReadOnlyList<SettingAction> Actions, ISettingActionHandler Handler, PluginCallGuard Guard, bool DevMode);

/// <summary>
/// Runs a button the person clicked. The click is the approval, except for a High or Critical action, a dev-folder plugin, or a
/// dangerous action under a strict policy. Nothing runs for a plugin whose policy mode is deny or unset. Every attempt is recorded.
/// </summary>
public sealed class PluginActions(Func<string, ToolMode?> modeOf, Func<bool> isStrict, string? auditPath)
{
    private readonly Dictionary<string, PluginActionTarget> targets = new(StringComparer.Ordinal);

    public void Add(PluginActionTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        targets[target.PluginId] = target;
    }

    public async Task<ActionResult> RunAsync(
        string pluginId, string actionId, string? repository, IApprovalChannel? channel, CancellationToken cancellationToken)
    {
        var (result, outcome) = await DecideAndRunAsync(pluginId, actionId, repository, channel, cancellationToken).ConfigureAwait(false);
        if (auditPath is not null)
        {
            // Ids are quoted as JSON: they come over a pipe.
            AuditLog.Append(auditPath, DateTime.UtcNow, string.Join(
                ' ', "action", "plugin=" + Quote(pluginId), "action=" + Quote(actionId), "repo=" + Quote(repository ?? string.Empty), "outcome=" + outcome));
        }

        return result;
    }

    private static string Quote(string text) => JsonSerializer.Serialize(text);

    private static (ActionResult, string) Fail(string outcome, string message) => (new ActionResult(false, message), outcome);

    private async Task<(ActionResult Result, string Outcome)> DecideAndRunAsync(
        string pluginId, string actionId, string? repository, IApprovalChannel? channel, CancellationToken cancellationToken)
    {
        if (!targets.TryGetValue(pluginId, out var target) || modeOf(pluginId) is null or ToolMode.Deny)
        {
            return Fail("denied", Strings.Format("PluginActionDenied", pluginId));
        }

        if (target.Actions.FirstOrDefault(a => a.Id == actionId && a.Kind == SettingActionKind.Invoke) is not { } action)
        {
            return Fail("unknown", Strings.Format("PluginActionUnknown", pluginId));
        }

        if (action.Danger >= DangerLevel.High || target.DevMode || (isStrict() && action.Danger > DangerLevel.None))
        {
            var subject = new ApprovalSubject(Strings.Format("PluginActionTitle", action.Title, pluginId), action.Description, pluginId);
            var arguments = JsonSerializer.Serialize(new { reason = Strings.Format("PluginActionReason", action.Title), action = actionId });
            if (!await ApprovalGate.ApproveAsync(channel, pluginId + "/" + actionId, arguments, () => DateTime.UtcNow, cancellationToken, level: action.Danger, subject: subject).ConfigureAwait(false))
            {
                return Fail("declined", Strings.Format("PluginActionDeclined", pluginId));
            }
        }

        // The plugin reads repo settings of the folder the current request names.
        var previous = ChatRequest.CurrentFolder;
        ChatRequest.CurrentFolder = repository;
        try
        {
            var (value, refused) = await target.Guard.RunAsync(
                channel, token => target.Handler.InvokeAsync(actionId, token), cancellationToken).ConfigureAwait(false);
            if (refused is not null)
            {
                return Fail(refused, Strings.Format(refused, pluginId));
            }

            if (value is null || (value.Message?.Length ?? 0) > target.Guard.MaxResultCharacters)
            {
                return Fail("too-large", Strings.Format("PluginResultTooLarge", pluginId));
            }

            return (value, value.Success ? "ok" : "failed");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nothing a plugin does here may reach the server.
            return Fail("error", Strings.Format("PluginActionFailed", pluginId, ex.Message));
        }
        finally
        {
            ChatRequest.CurrentFolder = previous;
        }
    }
}

/// <summary>The action pipe's lines: one JSON request and one reply, version 1. Anything unreadable decodes to null.</summary>
public static class PluginActionWire
{
    public const int Version = 1;
    public const int MaxRequestCharacters = 8 * 1024;
    public const string RequestKind = "plugin-action";
    public const string ReplyKind = "plugin-action-reply";
    public const string PipeNamePrefix = "AiDevHelpers.PluginAction.";

    public static string PipeNameForCurrentUser() =>
        PipeNamePrefix + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

    public static string EncodeRequest(string plugin, string action, string? repository) =>
        JsonSerializer.Serialize(new { v = Version, kind = RequestKind, plugin, action, repo = repository });

    public static string EncodeReply(ActionResult result) =>
        JsonSerializer.Serialize(new { v = Version, kind = ReplyKind, success = result.Success, message = result.Message, refresh = result.Refresh });

    public static (string Plugin, string Action, string? Repository)? DecodeRequest(string line) => Read<(string, string, string?)?>(line, RequestKind, root =>
        root.GetProperty("plugin").GetString() is { } plugin && root.GetProperty("action").GetString() is { } action
            ? (plugin, action, root.GetProperty("repo").GetString())
            : null);

    public static ActionResult? DecodeReply(string line) => Read(line, ReplyKind, root => new ActionResult(
        root.GetProperty("success").GetBoolean(), root.GetProperty("message").GetString() ?? string.Empty, root.GetProperty("refresh").GetBoolean()));

    private static T? Read<T>(string line, string kind, Func<JsonElement, T> build)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return root.GetProperty("v").GetInt32() == Version && root.GetProperty("kind").GetString() == kind ? build(root) : default;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return default;
        }
    }
}
