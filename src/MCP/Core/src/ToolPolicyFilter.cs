using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>What the gate does with a call after the policy has spoken.</summary>
public enum GateOutcome
{
    /// <summary>No policy objection. The existing rules (scope, dangerous tools) still apply.</summary>
    Continue,

    /// <summary>Ask the person on the tray, whatever the workspace roots say.</summary>
    Prompt,

    /// <summary>Refuse the call with <see cref="PolicyGateResult.Message"/>.</summary>
    Refuse,
}

public sealed record PolicyGateResult(GateOutcome Outcome, string? Message = null);

/// <summary>Turns the policy's decision into a gate outcome. Pure, so it is tested without a server.</summary>
public static class ToolPolicyGate
{
    /// <summary>
    /// A denied tool is refused. A request needs the tray: with no channel (stdio) it is refused too, because skipping the question would
    /// run the call unasked.
    /// </summary>
    public static PolicyGateResult Evaluate(ToolPolicy policy, string? toolName, bool hasApprovalChannel)
    {
        switch (policy.Decide(toolName))
        {
            case PolicyDecision.Refuse:
                return new PolicyGateResult(GateOutcome.Refuse, Strings.Format("PolicyDenied", toolName ?? string.Empty, ToolCatalog.CategoryOf(toolName) ?? string.Empty));
            case PolicyDecision.Ask:
                return hasApprovalChannel
                    ? new PolicyGateResult(GateOutcome.Prompt)
                    : new PolicyGateResult(GateOutcome.Refuse, Strings.Format("PolicyNeedsTray", toolName ?? string.Empty));
            default:
                return new PolicyGateResult(GateOutcome.Continue);
        }
    }
}

/// <summary>The policy step of the tool-call filter. It runs before every other rule, so no later shortcut can skip it.</summary>
public static class ToolPolicyFilter
{
    /// <summary>
    /// Returns a result when the call must stop here (denied, refused or not approved), else null. <paramref name="prompted"/> is true when the
    /// person was asked and said yes, so the scope rule does not ask a second time.
    /// </summary>
    public static async ValueTask<(CallToolResult? Result, bool Prompted)> CheckAsync(RequestContext<CallToolRequestParams> context, CancellationToken ct)
    {
        var toolName = context.Params?.Name;
        var hidden = IdeToolVisibility.Refusal(toolName);
        if (hidden is not null)
        {
            return (Error(hidden), false);
        }

        var policy = context.Services?.GetService<ToolPolicyStore>()?.Current() ?? ToolPolicy.Defaults;
        var channel = context.Services?.GetService<IApprovalChannel>();
        var gate = ToolPolicyGate.Evaluate(policy, toolName, channel is not null);
        switch (gate.Outcome)
        {
            case GateOutcome.Refuse:
                return (Error(gate.Message), false);
            case GateOutcome.Prompt:
                var argumentsJson = System.Text.Json.JsonSerializer.Serialize(context.Params?.Arguments);
                if (!await ApprovalGate.ApproveAsync(channel!, toolName!, argumentsJson, () => DateTime.UtcNow, ct).ConfigureAwait(false))
                {
                    return (Error(ApprovalGate.RefusalText(toolName!, argumentsJson)), false);
                }

                return (null, true);
            default:
                return (null, false);
        }
    }

    /// <summary>
    /// Adds the reason argument to every tool's input schema, so a client always has a place to say why it calls a tool. A High or Critical
    /// tool also lists it as required, and the text says so only there. The gate reads the reason from the call's arguments; the schema only tells the client to send it.
    /// </summary>
    public static void AddReasonSchema(ListToolsResult result)
    {
        foreach (var tool in result.Tools)
        {
            var schema = System.Text.Json.Nodes.JsonNode.Parse(tool.InputSchema.GetRawText()) as System.Text.Json.Nodes.JsonObject
                ?? new System.Text.Json.Nodes.JsonObject { ["type"] = "object" };
            var properties = schema["properties"] as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
            schema["properties"] = properties;
            var alwaysAsks = ToolClassification.RequiresApproval(tool.Name);
            var description = alwaysAsks ? ApprovalGate.ReasonDescription : ApprovalGate.OptionalReasonDescription;
            if (!properties.ContainsKey("reason"))
            {
                properties["reason"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "string", ["description"] = description };
            }
            else if (properties["reason"] is System.Text.Json.Nodes.JsonObject declared
                && declared["description"]?.GetValue<string>() == ApprovalGate.ReasonDescription)
            {
                // A method that declares the reason carries the generic text; a tool's own wording is left alone.
                declared["description"] = description;
            }

            if (alwaysAsks)
            {
                var required = schema["required"] as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray();
                schema["required"] = required;
                if (!required.Any(n => n?.GetValue<string>() == "reason"))
                {
                    required.Add("reason");
                }
            }

            tool.InputSchema = System.Text.Json.JsonSerializer.SerializeToElement(schema);
        }
    }

    /// <summary>Drops the tools of a denied category from a <c>tools/list</c> result.</summary>
    public static void HideDenied(ListToolsResult result, ToolPolicy policy)
    {
        for (var i = result.Tools.Count - 1; i >= 0; i--)
        {
            if (policy.IsDenied(result.Tools[i].Name))
            {
                result.Tools.RemoveAt(i);
            }
        }
    }

    private static CallToolResult Error(string? text) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = text ?? string.Empty }],
    };
}

/// <summary>
/// Checks the policy file every two seconds. When it changes, tells every open session that its tool list changed, so a client
/// that cached <c>tools/list</c> asks again and stops showing denied tools.
/// </summary>
internal sealed class ToolPolicyWatcher(ToolPolicyStore store) : Microsoft.Extensions.Hosting.BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var last = store.Current();
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var current = store.Current();
            if (ReferenceEquals(current, last))
            {
                continue;
            }

            last = current;
            await ControlSession.BroadcastAsync(server => server.SendNotificationAsync(NotificationMethods.ToolListChangedNotification, stoppingToken));
        }
    }
}
