using AiDevHelpers.AgentHelpers.Core.Services;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core;

/// <summary>What the stages of one tool call share. Created per call; the stages run in the order of <see cref="CallToolStages.Names"/>.</summary>
internal sealed class CallState(RequestContext<CallToolRequestParams> context)
{
    public RequestContext<CallToolRequestParams> Context { get; } = context;

    public string SessionId { get; } = context.Server.SessionId ?? string.Empty;

    /// <summary>True when the policy stage already asked the person, so the approval stage does not ask twice.</summary>
    public bool PromptedByPolicy { get; set; }

    public string ToolsetPath { get; set; } = ToolsetPaths.Standalone;

    public ToolsetLock? ToolsetLock { get; set; }

    /// <summary>Warnings from the repo settings, shown on the call that takes the lock and on no later call.</summary>
    public IReadOnlyList<string> LockWarnings { get; set; } = [];
}

/// <summary>The call filter as an ordered chain of single-purpose stages (a pure move of the former lambda; a test pins the order).</summary>
internal static class CallToolStages
{
    private static readonly (string Name, Func<CallState, CancellationToken, Task<CallToolResult?>> Run)[] BeforeStages =
    [
        ("server-control", (s, _) => Task.FromResult(ServerControl(s))),
        ("policy", Policy),
        ("token-ownership", (s, _) => Task.FromResult(TokenOwnership(s))),
        ("toolset-lock", (s, _) => Task.FromResult(ToolsetLockStage(s))),
        ("toolset-routing", (s, _) => Task.FromResult(ToolsetRoutingStage(s))),
        ("file-edit-root", (s, _) => Task.FromResult(FileEditRoot(s))),
        ("approval", Approval),
    ];

    private static readonly (string Name, Action<CallState, CallToolResult> Run)[] AfterStages =
    [
        ("error-flag", (state, result) => FlagError(result, state.Context.Params?.Name)),
        ("lock-warnings", LockWarnings),
        ("plan-ownership", PlanOwnershipRecord),
        ("format", Format),
    ];

    /// <summary>The stage names in run order: the before stages, the tool itself, then the after stages.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. BeforeStages.Select(s => s.Name), "tool", .. AfterStages.Select(s => s.Name)];

    public static async Task<CallToolResult> RunAsync(
        RequestContext<CallToolRequestParams> context,
        McpRequestHandler<CallToolRequestParams, CallToolResult> next,
        CancellationToken ct)
    {
        var state = new CallState(context);
        foreach (var (_, run) in BeforeStages)
        {
            var stop = await run(state, ct);
            if (stop is not null)
            {
                return stop;
            }
        }

        var result = await next(context, ct);
        foreach (var (_, run) in AfterStages)
        {
            run(state, result);
        }

        return result;
    }

    private static CallToolResult? ServerControl(CallState state)
    {
        var context = state.Context;
        // Remember this chat's server so a control change can be pushed to it, and refuse calls while not running.
        AiDevHelpers.MCP.Core.Services.ControlSession.Remember(context.Server);
        // Only tool calls count as activity: a ping keeps a session open but not a chat at work.
        AiDevHelpers.MCP.Core.Services.ActiveChats.Shared.Touch(context.Server.SessionId, AiDevHelpers.MCP.Core.Services.ChatRequest.CurrentFolder);
        var refusal = AiDevHelpers.MCP.Core.Services.ServerControlGate.Refusal(
            context.Params?.Name,
            AiDevHelpers.MCP.Core.Services.ServerControl.Read());
        if (refusal is not null)
        {
            return new ModelContextProtocol.Protocol.CallToolResult
            {
                IsError = true,
                Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = refusal }],
            };
        }
        return null;
    }

    private static async Task<CallToolResult?> Policy(CallState state, CancellationToken ct)
    {
        var context = state.Context;
        // The policy comes first, before any shortcut below (the IDE file_edit path included), so a denied or requested tool cannot skip it.
        var (policyResult, promptedByPolicy) = await ToolPolicyFilter.CheckAsync(context, ct);
        state.PromptedByPolicy = promptedByPolicy;
        return policyResult;
    }

    private static CallToolResult? TokenOwnership(CallState state)
    {
        var context = state.Context;
        var sessionId = state.SessionId;
        // A token planned in another chat session cannot be confirmed here.
        if (context.Params?.Arguments is { } arguments
            && arguments.TryGetValue("token", out var suppliedToken)
            && suppliedToken.ValueKind == System.Text.Json.JsonValueKind.String
            && !PlanOwnership.MayUse(suppliedToken.GetString() ?? string.Empty, sessionId))
        {
            return new ModelContextProtocol.Protocol.CallToolResult
            {
                IsError = true,
                Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = Strings.Get("TokenOtherSession") }],
            };
        }
        return null;
    }

    private static CallToolResult? ToolsetLockStage(CallState state)
    {
        var context = state.Context;
        var sessionId = state.SessionId;
        // Lock this session to its repo's toolset path at the first call that finds a repo. Routing by the locked path comes next.
        var toolsetLocks = context.Services?.GetService<AiDevHelpers.MCP.Core.Services.ToolsetSessionLock>();
        var toolsetOptions = context.Services?.GetService<Microsoft.Extensions.Options.IOptions<AiDevHelpers.MCP.Core.Services.IdeToolsOptions>>();
        // The path this call runs on: the locked one, or the server default while no repo is found.
        var toolsetPath = AiDevHelpers.MCP.Core.Services.ToolsetPaths.Standalone;
        AiDevHelpers.MCP.Core.Services.ToolsetLock? toolsetLock = null;
        // Warnings from the repo settings are shown on the call that takes the lock, and on no later call.
        IReadOnlyList<string> lockWarnings = [];
        if (toolsetLocks is not null && toolsetOptions is not null)
        {
            var lockedBefore = toolsetLocks.Find(sessionId);
            var locked = AiDevHelpers.MCP.Core.Services.ToolsetRepoDiscovery.LockFor(
                toolsetLocks,
                sessionId,
                toolsetOptions.Value,
                AiDevHelpers.MCP.Core.Services.ToolsetRepoDiscovery.ExplicitRepoArgument(context.Params?.Arguments),
                Directory.GetCurrentDirectory());
            toolsetLock = locked;
            if (locked is not null && !ReferenceEquals(lockedBefore, locked) && locked.Warnings is { Count: > 0 } fresh)
            {
                lockWarnings = fresh;
            }

            toolsetPath = locked?.Path ?? AiDevHelpers.MCP.Core.Services.ToolsetPaths.Normalize(toolsetOptions.Value.ToolsetPath);
        }
        state.ToolsetPath = toolsetPath;
        state.ToolsetLock = toolsetLock;
        state.LockWarnings = lockWarnings;
        return null;
    }

    private static CallToolResult? ToolsetRoutingStage(CallState state)
    {
        var context = state.Context;
        var toolsetPath = state.ToolsetPath;
        var routingRefusal = AiDevHelpers.MCP.Core.Services.ToolsetRouting.RefusalFor(context.Params?.Name, toolsetPath);
        if (routingRefusal is not null)
        {
            return new ModelContextProtocol.Protocol.CallToolResult
            {
                IsError = true,
                Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = routingRefusal }],
            };
        }
        return null;
    }

    private static CallToolResult? FileEditRoot(CallState state)
    {
        var context = state.Context;
        var toolsetLock = state.ToolsetLock;
        // On a locked toolset, file_edit with no root plans in the locked repo (before the approval gate reads the root).
        var injectedRoot = AiDevHelpers.MCP.Core.Services.FileEditLockedRoot.RootToInject(
            context.Params?.Name, context.Params?.Arguments, toolsetLock?.RepoRoot);
        if (injectedRoot is not null && context.Params?.Arguments is not null)
        {
            context.Params.Arguments["root"] = System.Text.Json.JsonSerializer.SerializeToElement(injectedRoot);
        }
        return null;
    }

    private static async Task<CallToolResult?> Approval(CallState state, CancellationToken ct)
    {
        var context = state.Context;
        var promptedByPolicy = state.PromptedByPolicy;
        // A dangerous tool needs the person's yes on the tray for this exact call. Only a host that registers a channel (HTTP) asks;
        // stdio registers none and keeps its behaviour.
        var approvalChannel = context.Services?.GetService<IApprovalChannel>();
        var toolName = context.Params?.Name;
        var argumentsJson = System.Text.Json.JsonSerializer.Serialize(context.Params?.Arguments);
        if (approvalChannel is not null && !promptedByPolicy && (ApprovalScope.GateLooksAt(toolName, argumentsJson) || ApprovalScope.PathGated(toolName)))
        {
            // Our workspace roots run without a prompt. Folders only Claude Code allows ask once; a yes is remembered (ApprovalScope).
            // Our roots: the configured approval roots plus the folders the tray indexes (indexer.json), which are the person's repos.
            var ourRoots = ApprovalScope.WithWorktreeRoots((context.Services?.GetService<IConfiguration>()?.GetSection("Approval:WorkspaceRoots").Get<string[]>() ?? [])
                .Concat(IndexerSettingsFile.Load(IndexerSettingsFile.DefaultPath()).Roots)
                .ToList());
            var claudeRoots = ApprovalScope.RootsFromClaudeSettings(Path.Combine(
                Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty, ".claude", "settings.json"));
            var claudeAllowed = ApprovalScope.ClaudeFoldersAllowed();
            // High and Critical always ask; Low asks only for paths outside the person's folders (the scope rule).
            // An elevated script, or a confirm that runs a delete or a forced push, asks at High even though the tool itself is Low.
            var raisedToHigh = ApprovalScope.RaisesToHigh(toolName, argumentsJson);
            if (raisedToHigh || ApprovalScope.GateAsks(toolName, argumentsJson, ourRoots, claudeRoots, claudeAllowed))
            {
                var askingForClaude = !ToolClassification.RequiresApproval(toolName) && !raisedToHigh && ApprovalScope.NeedsClaudeFolders(argumentsJson, ourRoots, claudeRoots);
                if (!await ApprovalGate.ApproveTimedAsync(approvalChannel, toolName!, argumentsJson, () => DateTime.UtcNow, ct, level: raisedToHigh ? DangerLevel.High : null, plannedCommand: SourceControlTools.ConfirmCommand(toolName, argumentsJson), subject: AiDevHelpers.MCP.Core.Tools.ExtensionTools.ApprovalSubjectFor(toolName, argumentsJson)).ConfigureAwait(false))
                {
                    return new ModelContextProtocol.Protocol.CallToolResult
                    {
                        IsError = true,
                        Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = ApprovalGate.RefusalText(toolName!, argumentsJson) }],
                    };
                }

                // The yes lets this call reach the paths it was asked about, and no others (see ApprovedPaths).
                if (ApprovalScope.PathGated(toolName))
                {
                    AiDevHelpers.Common.ApprovedPaths.Add(ApprovalScope.GatedPaths(argumentsJson).Where(p => !p.StartsWith('\0')));
                }

                if (askingForClaude)
                {
                    ApprovalScope.RememberClaudeFolders(true);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Sets <c>IsError</c> on a reply whose text is a JSON object with <c>"ok": false</c>, so a client sees a failure without reading it.
    /// Runs before the lock warnings and the budget fit, while the tool's own text is still whole.
    /// </summary>
    internal static void FlagError(CallToolResult result, string? toolName = null)
    {
        var answer = toolName is null ? null : NegativeAnswers.GetValueOrDefault(toolName);
        if (result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Any(block => SaysNotOk(block.Text, answer)))
        {
            result.IsError = true;
        }
    }

    /// <summary>
    /// Tools for which <c>"ok": false</c> can be the answer asked for. The value is the property that only an answered reply carries,
    /// so their real failures (ok and error alone) are still marked.
    /// </summary>
    private static readonly Dictionary<string, string> NegativeAnswers = new(StringComparer.Ordinal)
    {
        ["bookmark_remove"] = "removed",
        ["config_resolve"] = "kind",
        ["project_audit"] = "findings",
        ["workload_check"] = "missing",
    };

    private static bool SaysNotOk(string text, string? answer)
    {
        if (!text.AsSpan().TrimStart().StartsWith("{"))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(text);
            return document.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == System.Text.Json.JsonValueKind.False
                && (answer is null || !document.RootElement.TryGetProperty(answer, out _));
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private static void LockWarnings(CallState state, CallToolResult result)
    {
        var lockWarnings = state.LockWarnings;
        if (lockWarnings.Count > 0)
        {
            result.Content = [.. lockWarnings.Select(w => (ModelContextProtocol.Protocol.ContentBlock)new ModelContextProtocol.Protocol.TextContentBlock { Text = w }), .. result.Content];
        }
    }

    private static void PlanOwnershipRecord(CallState state, CallToolResult result)
    {
        var sessionId = state.SessionId;
        foreach (var block in result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>())
        {
            PlanOwnership.RecordFrom(block.Text, sessionId);
        }
    }

    private static void Format(CallState state, CallToolResult result)
    {
        var context = state.Context;
        // Fit the text to this caller's token budget (AgentHelpers). Runs after the plan tokens are recorded, so a cut never hides one.
        var registry = context.Services?.GetService<AgentAdapterRegistry>();
        if (registry is not null)
        {
            var caller = AgentFormatting.CallerFrom(context.Server.ClientInfo?.Name, context.Server.ClientInfo?.Version, null, null);
            var format = AgentFormatting.FormatFor(registry, caller);
            result.Content = result.Content
                .Select(block => block is ModelContextProtocol.Protocol.TextContentBlock text
                    ? new ModelContextProtocol.Protocol.TextContentBlock { Text = AgentFormatting.Fit(text.Text, format) }
                    : block)
                .ToList();
        }
    }
}
