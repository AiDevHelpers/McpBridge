# Route all IDE calls through IIdeBridge with preferred-IDE resolution
State: approved

## Units

### Unit 1: Widen IIdeBridge
Status: done (7eb12cad; on wip)

In src/MCP/Core/src/IdeBridgeClient.cs add to IIdeBridge: CallAsync overload with solutionPath, ide, instancePid; ListRunning() returning instance records (pid, ide, solutionPath, elevation). IdeInstanceBridge implements both over IdeInstanceRouter and VsInstanceRegistry. Add a FakeIdeBridge in MCP.Core tests. Tests first (TDD).

### Unit 2: Preferred-IDE resolution in the bridge
Status: done (5955cb7e; on wip)

IdeInstanceBridge resolves the target: explicit ide or instancePid wins, then RepoConfig.PreferredIde(solutionPath) (.claude/aidevhelpers.json) to break a tie, then the router default. Failing tests first: tie with preferred set, tie without, explicit ide overrides preferred, explicit pid overrides both.

### Unit 3: Migrate IdeTools
Status: done (IdeTools takes IIdeBridge; on wip)

Inject IIdeBridge into IdeTools (about 110 call sites) and replace static IdeInstanceRouter.CallAsync calls. Register the bridge in McpServiceCollectionExtensions. Existing IdeTools tests keep passing against the fake.

### Unit 4: Migrate remaining MCP.Core callers
Status: done (on wip; no static router calls outside the bridge)

CodeWorkTools, CompletionTools, FixCodeTools, OutputTools, SourceControlTools, ProjectTools, IdeResetTools, IdeInstanceLifecycle, VsSolutionBackend, VsCodeSolutionBackend, ServerControlRuntime, BridgeSettingsService, EventAutoSubscribeService, RepoOpenService, DebugElevationGuard, VsBridgeKeySource, VsBridgeBufferSource, McpServiceCollectionExtensions:275. Replace IIdeLogBridge with IIdeBridge or make IdeLogBridge a thin adapter over it.

### Unit 5: Tray callers
Status: done (TrayApp.cs and Instances.cs use IIdeBridge; on wip)

TrayApp.cs lines 73 and 232 use IIdeBridge instead of the static router and registry (tray references MCP.Core internals: expose the interface from a shared project if it cannot see it).

### Unit 6: Guard test
Status: done (src/MCP/Core/tests/Architecture/IdeBridgeUsageTests.cs; on wip)

Add an architecture test that fails when any file outside IdeBridgeClient.cs references IdeInstanceRouter or VsInstanceRegistry. Run the lite gate; merge the branch into local wip.
