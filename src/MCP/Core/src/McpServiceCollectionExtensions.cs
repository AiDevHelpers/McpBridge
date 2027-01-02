using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.Helpers.TerminalControl.Contracts;
using AiDevHelpers.Helpers.TerminalControl.Core;
using AiDevHelpers.Helpers.TerminalControl.Discovery;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Server;
using AiDevHelpers.AgentHelpers.Anthropic;
using AiDevHelpers.AgentHelpers.Clients;
using AiDevHelpers.AgentHelpers.Core.Extensions;
using AiDevHelpers.AgentHelpers.Core.Services;
using AiDevHelpers.AgentHelpers.DeepSeek;
using AiDevHelpers.AgentHelpers.OpenSource;
using AiDevHelpers.AgentHelpers.Qwen;

namespace AiDevHelpers.MCP.Core;

/// <summary>Registers the IDE bridge MCP tools, resources and terminal services with a host.</summary>
public static class McpServiceCollectionExtensions
{
    /// <summary>Adds the tray-edited indexer settings file as the last source, so what the tray sets wins. A missing file is fine.</summary>
    public static IConfigurationBuilder AddIndexerSettings(this IConfigurationBuilder configuration) =>
        configuration.AddJsonFile(Services.IndexerSettingsFile.DefaultPath(), optional: true, reloadOnChange: false);

    /// <summary>
    /// Adds the bridge tools, resources and terminal services and returns the MCP builder without a transport,
    /// so another MCP host can choose its own transport and add its own tools.
    /// </summary>
    public static IMcpServerBuilder AddAiDevHelpersMcp(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IdeToolsOptions>(configuration.GetSection("IdeTools"));
        services.Configure<ModelServerOptions>(options =>
            options.Apply(new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(
                AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(), null)));
        services.Configure<PlanOptions>(options =>
            options.Apply(new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(
                AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(), null)));
        services.Configure<CodeWorkOptions>(options =>
        {
            var settings = new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(
                AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(), null);
            options.Enabled = settings.IsEnabled(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.CodeWorkEnabled);
            options.DraftModelType = settings.GlobalText(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.CodeWorkDraftModelType, options.DraftModelType);
            options.DifficultModelType = settings.GlobalText(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.CodeWorkDifficultModelType, options.DifficultModelType);
        });
        services.Configure<CodeIndexOptions>(configuration.GetSection("CodeIndex"));
        services.AddHostedService<ClaudeUserSettingsSeeder>();
        services.AddSingleton<AiDevHelpers.Helpers.CodeIndexHelper.IActiveFolders>(AiDevHelpers.MCP.Core.Services.ActiveChats.Shared);
        services.AddSingleton<CodeIndexHostedService>();
        services.AddHostedService(sp => sp.GetRequiredService<CodeIndexHostedService>());

        // Instruction store (skills.instructionStore). Read at startup: changing it takes effect on restart.
        services.AddSingleton<AiDevHelpers.MCP.Core.Context.IContextSegmentSource, AiDevHelpers.MCP.Core.Context.UnavailableContextSegmentSource>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Instructions.IInstructionOptionsSource, AiDevHelpers.MCP.Core.Instructions.DefaultInstructionOptionsSource>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Instructions.InstructionCacheService>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Instructions.InstructionOptimizerService>();
        services.AddSingleton(_ => new AiDevHelpers.MCP.Core.Instructions.InstructionStoreService(AiDevHelpers.MCP.Core.Instructions.InstructionStoreService.DefaultRoot));
        bool instructionSkillEnabled = new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(
            AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(), null)
            .IsEnabled(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.InstructionStore);
        services.AddSingleton<AiDevHelpers.MCP.Core.Services.ToolsetSessionLock>();
        services.Configure<ScriptWatchOptions>(configuration.GetSection("ScriptWatch"));
        services.AddSingleton<ScriptRunTracker>(_ => new ScriptRunTracker());
        services.AddSingleton(sp => new ScriptRunService(
            sp.GetRequiredService<ScriptRunTracker>(),
            new AiDevHelpers.Common.Terminals.SystemTerminalProbe(),
            () => AiDevHelpers.Common.Terminals.TerminalRegistry.ForCurrentUser().Read(),
            AiDevHelpers.Common.Processes.CommandRunner.RunAsync,
            new InteractiveScriptRunner(sp.GetRequiredService<ITerminalSessionManager>()).RunAsync,
            (root, script, args, ct) => sp.GetRequiredService<IElevVisibleRunner>().RunVisibleAsync(root, script, args, ct)));
        if (RepoSettings.GlobalAllowAllWarning(configuration) is { } globalAllowAll)
        {
            Console.Error.WriteLine(globalAllowAll);
        }

        // Semantic index (index_repo, index_status, index_pause, index_files_changed, semantic_grep). The database opens on first use.
        services.Configure<AiDevHelpers.MCP.Core.Semantic.SemanticIndexOptions>(configuration.GetSection("SemanticIndex"));
        services.AddAiDevSqlite(AiDevHelpers.Data.Database.Sqlite.StorageLocationProvider.ResolveDatabasePath());
        services.AddSingleton<AiDevHelpers.Data.Core.IEmbedder>(sp => new AiDevHelpers.Data.Core.OllamaEmbedder(
            new System.Net.Http.HttpClient
            {
                BaseAddress = AiDevHelpers.Helpers.ModelServerHelper.ModelServerAddress.Resolve(),
                Timeout = TimeSpan.FromSeconds(60),
            },
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiDevHelpers.MCP.Core.Semantic.SemanticIndexOptions>>().Value.EmbedModel));
        services.AddSingleton<AiDevHelpers.Data.Core.SemanticIndexService>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Semantic.SemanticIndexRuntime>();
        services.AddSingleton<AiDevHelpers.Data.Core.SessionStore>();
        services.AddSingleton<AiDevHelpers.Data.Core.SavingsLedger>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Sessions.ISessionDistiller>(_ =>
            new AiDevHelpers.MCP.Core.Sessions.ModelSessionDistiller(AiDevHelpers.Helpers.ModelServerHelper.ModelServerGenerator.CreateDefault()));

        services.AddSingleton<ISessionRegistry, SessionRegistry>();
        services.AddSingleton<ITerminalConfigurationDiscovery, TerminalConfigurationDiscovery>();
        services.AddSingleton<ITerminalSessionManager, TerminalSessionManager>();
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.TestMonitorService>();
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.ServerControlService>();
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.BridgeSettingsService>();
        services.AddSingleton(_ => new AiDevHelpers.Helpers.ModelServerHelper.OllamaHealthMonitor(new System.Net.Http.HttpClient()));
        // The context-clean stages post to /api/generate on the configured model server (ModelServerAddress).
        services.AddSingleton(_ => new System.Net.Http.HttpClient
        {
            BaseAddress = AiDevHelpers.Helpers.ModelServerHelper.ModelServerAddress.Resolve(),
            Timeout = TimeSpan.FromSeconds(60),
        });
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.OllamaHealthService>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Debugger.DebuggerEventService>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Debugger.IDebuggerEventCapture>(sp => sp.GetRequiredService<AiDevHelpers.MCP.Core.Debugger.DebuggerEventService>());
        services.AddSingleton<AiDevHelpers.MCP.Core.Debugger.DebuggerProblemService>();
        services.AddSingleton<AiDevHelpers.MCP.Core.Debugger.IDebuggerProblemCapture>(sp => sp.GetRequiredService<AiDevHelpers.MCP.Core.Debugger.DebuggerProblemService>());
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AiDevHelpers.MCP.Core.ContextClean.ContextHelperConfig()));
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.PromptAssessor>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.StrippingHealthAnalyzer>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.DeduplicationStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.LogStrippingStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.CodeBlockCollapsingStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.ConversationSummarizationStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.ToolCallCompressionStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.TokenBudgetStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.ChunkingStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.ConversationalGarbageStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.FormattingNormalizationStage>();
        services.AddSingleton<AiDevHelpers.MCP.Core.ContextClean.ContextCleanerService>();
        // intercepts.draftGuidance: advisory draft-model step for build_adaptive_context (unit 3d).
        services.AddSingleton<AiDevHelpers.MCP.Core.SimpleModelInterceptor.IDraftModel>(_ =>
            new AiDevHelpers.MCP.Core.SimpleModelInterceptor.ModelServerDraftModel(
                AiDevHelpers.Helpers.ModelServerHelper.ModelServerGenerator.CreateDefault()));
        services.AddOptions<AiDevHelpers.Helpers.CodeWorkHelper.CodeWorkOptions>();
        services.AddSingleton<AiDevHelpers.Helpers.CodeWorkHelper.IFileReindexer, AiDevHelpers.Helpers.CodeWorkHelper.NoOpFileReindexer>();
        services.AddSingleton<AiDevHelpers.Helpers.FileEditHelper.IIdeEditRouter, AiDevHelpers.MCP.Core.Services.IdeEditRouter>();
        services.AddSingleton<AiDevHelpers.Helpers.FileEditHelper.IIdeEditApplier, AiDevHelpers.MCP.Core.Services.IdeEditApplier>();
        // Every registered IFileTypeHelper joins the router: a helper is added to DI, not to the router by hand.
        services.AddSingleton(sp =>
        {
            var router = new AiDevHelpers.Helpers.FileEditHelper.FileTypeRouter();
            foreach (var helper in sp.GetServices<AiDevHelpers.Helpers.FileEditHelper.IFileTypeHelper>())
                router.Register(helper);
            return router;
        });
        services.AddSingleton(sp => new AiDevHelpers.Helpers.FileEditHelper.FileEditService(
            new AiDevHelpers.Helpers.FileEditHelper.FileEditEngine(
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiDevHelpers.Helpers.CodeWorkHelper.CodeWorkOptions>>().Value.RequireAnchorMatch,
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiDevHelpers.Helpers.CodeWorkHelper.CodeWorkOptions>>().Value.BackupPath),
            sp.GetRequiredService<AiDevHelpers.Helpers.FileEditHelper.IIdeEditRouter>(),
            sp.GetRequiredService<AiDevHelpers.Helpers.FileEditHelper.IIdeEditApplier>(),
            sp.GetRequiredService<AiDevHelpers.Helpers.FileEditHelper.FileTypeRouter>()));
        services.AddSingleton<AiDevHelpers.Helpers.CodeWorkHelper.PatchEngine>();
        services.AddSingleton<AiDevHelpers.MCP.Core.SimpleModelInterceptor.SimpleModelServerInterceptorService>();
        services.AddSingleton<ProcessElevRunner>();
        services.AddSingleton<IElevRunner>(sp => sp.GetRequiredService<ProcessElevRunner>());
        services.AddSingleton<IElevSecretRunner>(sp => sp.GetRequiredService<ProcessElevRunner>());
        // The one production bridge. The static git tools cannot take constructor injection, so the same instance is bound to them here.
        // One caller per MCP session: the chat id is made once here; the worktree is the repo root of the server's folder.
        var callerIdentity = new CallerIdentity(
            () => AiDevHelpers.Common.RepoSettingsFile.FindRepoRootFromFolder(Directory.GetCurrentDirectory()),
            () => null,
            () => null,
            () => ChatRequest.Current);
        var ideBridge = new IdeInstanceBridge(caller: () => callerIdentity.Current);
        SourceControlTools.BindBridge(ideBridge);
        services.AddSingleton<IIdeBridge>(ideBridge);
        services.AddSingleton(sp =>
        {
            var opener = new IdeSolutionOpener(
                new DevenvSolutionLauncher(sp.GetService<IElevRunner>()),
                solution => ideBridge.ListRunning().FirstOrDefault(i => i.Ide == "VisualStudio" && string.Equals(i.SolutionPath, solution, StringComparison.OrdinalIgnoreCase)),
                IdeSolutionOpener.PipeAnswers,
                (delay, ct) => Task.Delay(delay, ct),
                () => DateTime.UtcNow,
                TimeSpan.FromSeconds(60));
            return new PackageUpdateCoordinator(
                new AiDevHelpers.Helpers.PackageHelper.PackageApplyService(
                    new AiDevHelpers.Helpers.PackageHelper.ProcessPackageRunner(),
                    new AiDevHelpers.Helpers.PackageHelper.NuGetPackageSupport(PackageTools.SharedHttp)),
                ideBridge,
                opener.OpenAsync);
        });
        services.AddSingleton(sp =>
        {
            var opener = new IdeSolutionOpener(
                new DevenvSolutionLauncher(sp.GetService<IElevRunner>()),
                solution => ideBridge.ListRunning().FirstOrDefault(i => i.Ide == "VisualStudio" && string.Equals(i.SolutionPath, solution, StringComparison.OrdinalIgnoreCase)),
                IdeSolutionOpener.PipeAnswers,
                (delay, ct) => Task.Delay(delay, ct),
                () => DateTime.UtcNow,
                TimeSpan.FromSeconds(60));
            return new ExtensionInstallCoordinator(
                ExtensionTools.Service.Value,
                ideBridge,
                opener.OpenAsync,
                _ => Task.FromResult(AiDevHelpers.MCP.Core.Services.DevenvLauncher.OpenEmpty()),
                (delay, ct) => Task.Delay(delay, ct));
        });
        services.AddSingleton<IElevVerifier>(sp => sp.GetRequiredService<ProcessElevRunner>());
        services.AddSingleton<IElevScanner>(sp => sp.GetRequiredService<ProcessElevRunner>());
        services.AddSingleton<IElevInstaller>(sp => sp.GetRequiredService<ProcessElevRunner>());
        services.AddSingleton<IElevVisibleRunner>(sp => sp.GetRequiredService<ProcessElevRunner>());
        services.AddSingleton(sp => new ToolInstallService(
            sp.GetRequiredService<IElevInstaller>(),
            new AiDevHelpers.Common.Terminals.SystemTerminalProbe(),
            AiDevHelpers.Common.Terminals.TerminalRegistry.ForCurrentUser()));
        services.AddSingleton(_ => new AiDevHelpers.MCP.Core.Services.DotnetDiagService());
        services.AddSingleton(_ => new AiDevHelpers.Helpers.SourceControlHelper.GitHubService(new AiDevHelpers.Helpers.SourceControlHelper.ProcessGhRunner()));
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.RepoOpenService>();
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.EventAutoSubscribeService>();
        services.AddSingleton(_ => new ToolPolicyStore(ToolPolicyStore.DefaultPath));
        services.AddHostedService<ToolPolicyWatcher>();
        services.AddSingleton(sp => new AiDevHelpers.MCP.Core.Services.TimerRegistry(
            TimeProvider.System,
            new AiDevHelpers.MCP.Core.Services.SessionTimerSink(
                owner => AiDevHelpers.MCP.Core.Services.TimerNotifications.For(owner, sp.GetService(typeof(AiDevHelpers.MCP.Core.Services.ITimerOwners)) as AiDevHelpers.MCP.Core.Services.ITimerOwners)),
            perOwner: 20,
            total: 200));
        services.AddHostedService<AiDevHelpers.MCP.Core.Services.TimerTickService>();
        services.AddSingleton(sp => AiDevHelpers.MCP.Core.Services.TimerEventsRoute.Configure(sp));

        // Caller-aware formatting (AiDevHelpers.AgentHelpers): the model adapter and client adapter for each caller.
        services.AddAgentHelpers()
            .AddAdapter<AnthropicAgentAdapter>()
            .AddAdapter<DeepSeekAgentAdapter>()
            .AddAdapter<QwenAgentAdapter>()
            .AddAdapter<OpenSourceAgentAdapter>()
            .AddAdapter<CopilotClientAdapter>()
            .AddAdapter<CursorClientAdapter>()
            .AddAdapter<ContinueClientAdapter>();

        var mcpBuilder = services
            .AddMcpServer()
            .WithRequestFilters(filters => filters.AddListToolsFilter(next => async (context, ct) =>
            {
                // A denied category's tools are left out of the list. The call-side refusal below is the real control.
                var result = await next(context, ct);
                ToolPolicyFilter.HideDenied(result, (context.Services?.GetService<ToolPolicyStore>()?.Current()) ?? ToolPolicy.Defaults);
                IdeToolVisibility.HideIde(result);
                ToolPolicyFilter.AddReasonSchema(result);
                return result;
            }))
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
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

                // The policy comes first, before any shortcut below (the IDE file_edit path included), so a denied or requested tool cannot skip it.
                var (policyResult, promptedByPolicy) = await ToolPolicyFilter.CheckAsync(context, ct);
                if (policyResult is not null)
                {
                    return policyResult;
                }

                // A token planned in another chat session cannot be confirmed here.
                var sessionId = context.Server.SessionId ?? string.Empty;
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

                var routingRefusal = AiDevHelpers.MCP.Core.Services.ToolsetRouting.RefusalFor(context.Params?.Name, toolsetPath);
                if (routingRefusal is not null)
                {
                    return new ModelContextProtocol.Protocol.CallToolResult
                    {
                        IsError = true,
                        Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = routingRefusal }],
                    };
                }

                // On a locked toolset, file_edit with no root plans in the locked repo (before the approval gate reads the root).
                var injectedRoot = AiDevHelpers.MCP.Core.Services.FileEditLockedRoot.RootToInject(
                    context.Params?.Name, context.Params?.Arguments, toolsetLock?.TrustedRoot);
                if (injectedRoot is not null && context.Params?.Arguments is not null)
                {
                    context.Params.Arguments["root"] = System.Text.Json.JsonSerializer.SerializeToElement(injectedRoot);
                }

                // A dangerous tool needs the person's yes on the tray for this exact call. Only a host that registers a channel (HTTP) asks;
                // stdio registers none and keeps its behaviour.
                var approvalChannel = context.Services?.GetService<IApprovalChannel>();
                var toolName = context.Params?.Name;
                // A yes for this call approves its paths for this call only (see ApprovedPaths).
                using var approvalScope = AiDevHelpers.Common.ApprovedPaths.Scope();
                if (approvalChannel is not null && !promptedByPolicy && (ToolClassification.RequiresApproval(toolName) || ApprovalScope.PathGated(toolName)))
                {
                    var argumentsJson = System.Text.Json.JsonSerializer.Serialize(context.Params?.Arguments);
                    // Our workspace roots run without a prompt. Folders only Claude Code allows ask once; a yes is remembered (ApprovalScope).
                    // Our roots: the configured approval roots plus the folders the tray indexes (indexer.json), which are the person's repos.
                    var ourRoots = ApprovalScope.WithWorktreeRoots((context.Services?.GetService<IConfiguration>()?.GetSection("Approval:WorkspaceRoots").Get<string[]>() ?? [])
                        .Concat(IndexerSettingsFile.Load(IndexerSettingsFile.DefaultPath()).Roots)
                        .Concat(toolsetLock?.TrustedRoot is { } trustedRoot ? [trustedRoot] : Array.Empty<string>())
                        .ToList());
                    var claudeRoots = ApprovalScope.RootsFromClaudeSettings(Path.Combine(
                        Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty, ".claude", "settings.json"));
                    var claudeAllowed = ApprovalScope.ClaudeFoldersAllowed();
                    // High and Critical always ask; Low asks only for paths outside the person's folders (the scope rule).
                    // A confirm that runs a delete or a forced push asks at High even though the tool itself is Low.
                    var raisedToHigh = !ToolClassification.RequiresApproval(toolName) && SourceControlTools.ConfirmNeedsHigh(toolName, argumentsJson);
                    if (ToolClassification.RequiresApproval(toolName) || raisedToHigh || ApprovalScope.GateAsks(toolName, argumentsJson, ourRoots, claudeRoots, claudeAllowed))
                    {
                        var askingForClaude = !ToolClassification.RequiresApproval(toolName) && !raisedToHigh && ApprovalScope.NeedsClaudeFolders(toolName, argumentsJson, ourRoots, claudeRoots);
                        if (!await ApprovalGate.ApproveTimedAsync(approvalChannel, toolName!, argumentsJson, () => DateTime.UtcNow, ct, level: raisedToHigh ? DangerLevel.High : null, plannedCommand: SourceControlTools.ConfirmCommand(toolName, argumentsJson), subject: AiDevHelpers.MCP.Core.Tools.ExtensionTools.ApprovalSubjectFor(toolName, argumentsJson)).ConfigureAwait(false))
                        {
                            return new ModelContextProtocol.Protocol.CallToolResult
                            {
                                IsError = true,
                                Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = ApprovalGate.RefusalText(toolName!, argumentsJson) }],
                            };
                        }

                        // The person said yes to these paths: this call may reach them.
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

                var result = await next(context, ct);
                if (lockWarnings.Count > 0)
                {
                    result.Content = [.. lockWarnings.Select(w => (ModelContextProtocol.Protocol.ContentBlock)new ModelContextProtocol.Protocol.TextContentBlock { Text = w }), .. result.Content];
                }

                foreach (var block in result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>())
                {
                    PlanOwnership.RecordFrom(block.Text, sessionId);
                }

                // First run with Claude Code: install the stop hook. Registered by the server host only.
                context.Services?.GetService<AiDevHelpers.MCP.Core.Hooks.ClaudeCodeHookInstaller>()?.EnsureInstalled(context.Server.ClientInfo?.Name);

                // Fit the text to this caller's token budget (AgentHelpers). Runs after the plan tokens are recorded, so a cut never hides one.
                var registry = context.Services?.GetService<AgentAdapterRegistry>();
                if (registry is not null)
                {
                    var caller = AgentFormatting.CallerFrom(context.Server.ClientInfo?.Name, context.Server.ClientInfo?.Version, null, null);
                    var format = AgentFormatting.FormatFor(registry, caller);
                    result.Content = result.Content
                        .Select(block => block is ModelContextProtocol.Protocol.TextContentBlock text
                            ? new ModelContextProtocol.Protocol.TextContentBlock
                            {
                                // file_read is JSON: its lines are dropped to fit, so the reply stays valid JSON.
                                Text = toolName == "file_read"
                                    ? AiDevHelpers.MCP.Core.Services.FileReadReplyFit.Fit(text.Text, format.ContextTokenBudget)
                                    : AgentFormatting.Fit(text.Text, format),
                            }
                            : block)
                        .ToList();
                }

                return result;
            }))
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
                // intercepts.contextClean: clean build_adaptive_context's prompt before the tool runs (AiDevHelpers's step 1).
                var cleaner = context.Services?.GetService<AiDevHelpers.MCP.Core.ContextClean.ContextCleanerService>();
                var repoRoot = context.Services?.GetService<AiDevHelpers.MCP.Core.Services.ToolsetSessionLock>()?.Find(context.Server.SessionId ?? string.Empty)?.RepoRoot;
                if (cleaner is not null
                    && AiDevHelpers.MCP.Core.ContextClean.ContextCleanFilter.ShouldIntercept(context.Params?.Name)
                    && AiDevHelpers.MCP.Core.ContextClean.ContextCleanFilter.Enabled(repoRoot))
                {
                    var optimizer = context.Services?.GetService<AiDevHelpers.MCP.Core.Instructions.InstructionOptimizerService>();
                    _ = await AiDevHelpers.MCP.Core.ContextClean.ContextCleanFilter.ApplyAsync(
                        context.Params?.Name,
                        context.Params?.Arguments,
                        new AiDevHelpers.MCP.Core.ContextClean.ContextCleanerPromptCleaner(cleaner),
                        taskType => string.Join("\n\n", new[]
                        {
                            repoRoot is null ? null : optimizer?.TryInjectRelevantDoc(repoRoot, taskType),
                            AiDevHelpers.MCP.Core.Instructions.InstructionStoreService.InjectionEnabled
                                && context.Params?.Arguments is { } promptArgs
                                && promptArgs.TryGetValue("prompt", out System.Text.Json.JsonElement promptNode)
                                && promptNode.ValueKind == System.Text.Json.JsonValueKind.String
                                ? new AiDevHelpers.MCP.Core.Instructions.InstructionStoreService(
                                    AiDevHelpers.MCP.Core.Instructions.InstructionStoreService.DefaultRoot)
                                    .SelectRelevantSections(promptNode.GetString() ?? string.Empty, taskType)
                                : null,
                        }.Where(part => !string.IsNullOrWhiteSpace(part))) is { Length: > 0 } injected ? injected : null,
                        ct).ConfigureAwait(false);
                }

                return await next(context, ct);
            }))
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
                // intercepts.draftGuidance: after context cleaning, advise on the cleaned prompt (AiDevHelpers's step 2).
                var advisor = context.Services?.GetService<AiDevHelpers.MCP.Core.SimpleModelInterceptor.SimpleModelServerInterceptorService>();
                var draftRoot = context.Services?.GetService<AiDevHelpers.MCP.Core.Services.ToolsetSessionLock>()?.Find(context.Server.SessionId ?? string.Empty)?.RepoRoot;
                if (advisor is not null
                    && AiDevHelpers.MCP.Core.SimpleModelInterceptor.DraftGuidanceFilter.ShouldIntercept(context.Params?.Name)
                    && AiDevHelpers.MCP.Core.SimpleModelInterceptor.DraftGuidanceFilter.Enabled(draftRoot))
                {
                    _ = await AiDevHelpers.MCP.Core.SimpleModelInterceptor.DraftGuidanceFilter.ApplyAsync(
                        context.Params?.Name,
                        context.Params?.Arguments,
                        (prompt, token) => advisor.TryAdviseAsync(prompt, token),
                        ct).ConfigureAwait(false);
                }

                return await next(context, ct);
            }))
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
                // intercepts.debuggerTelemetry: one timed ToolExecution event per tool call; a thrown exception is recorded and rethrown.
                var capture = context.Services?.GetService<AiDevHelpers.MCP.Core.Debugger.IDebuggerEventCapture>();
                var repoRoot = context.Services?.GetService<AiDevHelpers.MCP.Core.Services.ToolsetSessionLock>()?.Find(context.Server.SessionId ?? string.Empty)?.RepoRoot;
                if (capture is null || !AiDevHelpers.MCP.Core.Debugger.DebuggerCallTelemetry.Enabled(repoRoot))
                {
                    return await next(context, ct);
                }

                return await AiDevHelpers.MCP.Core.Debugger.DebuggerCallTelemetry.RunAsync(
                    capture,
                    context.Params?.Name ?? string.Empty,
                    context.Server.ClientInfo?.Name,
                    async () => await next(context, ct),
                    result => result.IsError == true);
            }))
            .WithResources<McpDocumentationResources>()
            .WithTools<IdeTools>()
            .WithTools<VsUiDelayTools>()
            .WithTools<ConfigTools>()
            .WithTools<PluginLogTools>()
            .WithTools<ErrorTools>()
            .WithTools<AiDevHelpers.MCP.Core.Tools.DebuggerAnalysisTools>()
            .WithTools<ExtensionTools>()
            .WithTools<TestingTools>()
            .WithTools<BookmarkTools>()
            .WithTools<TimerTools>()
            .WithTools<CodeIndexTools>()
            .WithTools<SemanticIndexTools>()
            .WithTools<SessionTools>()
            .WithTools<TokenEconomyTools>()
            .WithTools<HelpTools>()
            .WithTools<ModelServerTools>()
            .WithTools<DiffSummarizeTools>()
            .WithTools<CodeWorkTools>()
            .WithTools<SnippetTools>()
            .WithTools<CompletionTools>()
            .WithTools<FixCodeTools>()
            .WithTools<FileEditTools>()
            .WithTools<FileReadTools>()
            .WithTools<ContainerTools>()
            .WithTools<LintTools>()
            .WithTools<LocalizationTools>()
            .WithTools<PreferredIdeTools>()
            .WithTools<SourceControlTools>()
            .WithTools<GitHubTools>()
            .WithTools<IdeResetTools>()
            .WithTools<TestHostTools>()
            .WithTools<OutputTools>()
            .WithTools<SelfTestTools>()
            .WithTools<GateTools>()
            .WithTools<PlanTools>()
            .WithTools<ContextDiagTools>()
            .WithTools<AgentConfigTools>()
            .WithTools<PackageTools>()
            .WithTools<ProjectTools>()
            .WithTools<ServerControlTools>()
            .WithTools<TerminalSessionTools>()
            .WithTools<ScriptHelperTools>()
            .WithTools<SecretRunTools>()
            .WithTools<RepoSetupTools>()
            .WithTools<ScriptRunTools>()
            .WithTools<ToolInstallTools>()
            .WithTools<DotnetDiagTools>();

        var skills = new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(
            AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(), null);
        if (skills.IsEnabled(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.SkillAdaptiveContext))
        {
            mcpBuilder.WithTools<AiDevHelpers.MCP.Core.Context.AdaptiveContextTools>();
        }

        if (skills.IsEnabled(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.SkillProcessTools))
        {
            mcpBuilder.WithTools<ManagedProcessTools>();
        }

        if (skills.IsEnabled(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.SkillWslTools))
        {
            mcpBuilder.WithTools<WslTools>();
            mcpBuilder.WithTools<SkillTools>();
        }

        if (instructionSkillEnabled)
        {
            mcpBuilder.WithTools<AiDevHelpers.MCP.Core.Instructions.InstructionTools>();
        }

        return mcpBuilder;
    }
}
