# Route all IDE calls through IIdeBridge with preferred-IDE resolution
State: implementing
Change: Review findings: router lives in external/IdeHelpers submodule; IDE calls return raw JSON so BridgeReply alone loses data; IIdeBridge must be public (user decision); preferred IDE is ignored when solutionPath is null, fix in the bridge (user decision); guard forbids direct new IdeInstanceBridge( outside composition roots (user decision); caller list and line numbers corrected.
Branch: feat/ide-bridge-interface
Worktree: F:\source\McpBridge-wt\ide-bridge-interface

## Units

### Unit 1: Widen and publish IIdeBridge
Status: done
Review: model=sonnet prompt=0f3784d367c5
Sonnet review 2026-12-18, folded into the revised unit. Router/registry are in external/IdeHelpers. BridgeReply drops solution_path, busy, hint, instances: raw JSON method is primary. IIdeBridge public (user decision). Keep old CallAsync overload; guard empty/non-JSON reply; one shared FakeIdeBridge; register in DI (not registered today).
Commit: 7eb12cad

Tests first. In src/MCP/Core/src/IdeBridgeClient.cs make IIdeBridge, BridgeReply and IdeInstanceBridge public. Add to IIdeBridge: Task<string> CallRawAsync(action, args, solutionPath, ct, ide, instancePid) as the primary method (router JSON passes through unchanged: solution_path, busy, hint, instances); string ListInstancesJson(); IReadOnlyList<VsInstance> ListRunning(); VsInstance? FindBySolution(path). Keep the existing CallAsync(ide, action, args, ct) so DebuggerControlService and its tests compile; build BridgeReply on CallRawAsync and test an empty or non-JSON reply. Add one shared FakeIdeBridge in tests/Services and fold DebuggerControlServiceTests.FakeBridge into it. Register IIdeBridge as a singleton in McpServiceCollectionExtensions (not registered today). Router and registry live in the external/IdeHelpers submodule (AiDevHelpers.IdeHelpers.Core).

### Unit 2: Preferred-IDE resolution in the bridge
Status: done
Review: model=sonnet prompt=0f3784d367c5
Sonnet review 2026-12-18, folded into the revised unit. Router already breaks ties by preferred IDE only when solutionPath is set; gap is the null-solutionPath path, fixed in the bridge (user decision). Apply only VisualStudio/VsCode preference values. Hard-coded ide callers stay (open user question). IdeEditApplier.cs:18 bug to fix.
Commit: pending-commit

The router already breaks a tie by RepoConfig.PreferredIde(solutionPath) when solutionPath is set, ide is empty, several instances match and no pid is given (tests in external/IdeHelpers RepoConfigTests.cs:140-220). The gap: with a null solutionPath the preference is never read. Failing tests first in MCP.Core tests: IdeInstanceBridge with a null solutionPath derives the current repo root, reads .claude/aidevhelpers.json and passes a concrete ide (VisualStudio or VsCode only; ignore other values such as dotnet) to the router; explicit ide wins; explicit instancePid wins; no preference leaves the router default. No submodule change. Hard-coded ide callers (IdeEditApplier, VsBridgeKeySource, the two solution backends) stay as they are: the user asked why the preference should not override them and has not yet decided. Fix IdeEditApplier.cs:18 so a preferred VsCode is not reported unsupported.

### Unit 3: Migrate IdeTools
Status: pending
Review: model=sonnet prompt=0f3784d367c5
Sonnet review 2026-12-18, folded into the revised unit. IdeTools is a primary-constructor class registered with WithTools, so DI injection works. Use CallRawAsync (Task<string>). Three registry uses at lines 27-31, 43, 1870; ResolveSolution becomes an instance method. Three test files construct IdeTools directly. No default new IdeInstanceBridge() in production.

IdeTools (primary constructor, not static, registered with WithTools<IdeTools>) takes IIdeBridge. Replace the 110 IdeInstanceRouter.CallAsync( calls with bridge.CallRawAsync( (Task<string>), IdeInstanceRouter.ListInstances() at line 60 with ListInstancesJson(), and the three VsInstanceRegistry uses (lines 27-31 opener seam, 43 ResolveSolution made an instance method, 1870 ide_of_pid) with the interface. Update IdeToolsCallTests.cs:62, OpenDocumentToolTests.cs:12 and OpenSolutionToolTests.cs:13 to pass FakeIdeBridge; no default new IdeInstanceBridge() in production code. Check IdeSolutionOpener.PipeAnswers.

### Unit 4: Migrate remaining MCP.Core callers
Status: pending
Review: model=sonnet prompt=0f3784d367c5
Sonnet review 2026-12-18, folded into the revised unit. Caller list was incomplete (IdeEditApplier, IdeEditRouter, BridgeSettingsService added). McpServiceCollectionExtensions:275 is unrelated. DebugElevationGuard and IdeInstanceLifecycle are static: instance or parameter. Key/Buffer sources keep the sync wrapper. IdeLogBridge becomes an adapter; keep IIdeLogBridge. CodeWorkTools has three test files constructing it.

Take IIdeBridge in: CodeWorkTools (update CodeWorkExecuteTests.cs:65, CodeWorkMethodsTests.cs:47, CodeWorkToolsTests.cs:85), CompletionTools, FixCodeTools, OutputTools, SourceControlTools, ProjectTools, IdeResetTools, IdeEditApplier (lines 55, 96, 105), IdeEditRouter (line 18), VsSolutionBackend, VsCodeSolutionBackend, ServerControlRuntime (quiesce, lines 460/466; check how it is constructed), BridgeSettingsService (IdeBridgeClient.cs:56-80), EventAutoSubscribeService, RepoOpenService, BookmarkTools (replace new IdeInstanceBridge()). Static classes DebugElevationGuard and IdeInstanceLifecycle become instances or take the bridge as a parameter; VsBridgeKeySource and VsBridgeBufferSource get bridge delegates for their existing func seams and keep the sync wrapper. IdeLogBridge becomes a thin adapter over IIdeBridge.CallRawAsync; keep IIdeLogBridge (log-source tests use it). The McpServiceCollectionExtensions:275 item is dropped (unrelated line).

### Unit 5: Tray callers
Status: pending
Review: model=sonnet prompt=0f3784d367c5
Sonnet review 2026-12-18, folded into the revised unit. Line numbers were wrong (82 and 249). Tray already references MCP.Core; public interface needs no shared project. ValidInstances is static and timer-driven: use sync ListRunning. Calls are pid-explicit: no preference routing. Tray tests should not change.

TrayApp.cs line 82 (InstanceActions lambda) and line 249 (ValidInstances, sync ListRunning on a timer) use IIdeBridge. Tray already references MCP.Core and the interface is public, so no shared project and no InternalsVisibleTo. Tray composes its own IdeInstanceBridge at its composition root (the one allowed direct new there). Calls are pid-explicit, so no preference routing. InstanceActionsTests and InstancesTests should not change.

### Unit 6: Guard test, gate, merge
Status: pending
Review: model=sonnet prompt=0f3784d367c5
Sonnet review 2026-12-18, folded into the revised unit. Allow external/ and IdeBridgeClient.cs; match code tokens, not comments or cref. Put the guard in MCP.Core tests next to HardCodedStringTests.cs. Forbid new IdeInstanceBridge( outside composition roots (user decision).

Add an architecture test in src/MCP/Core/tests (like HardCodedStringTests.cs and DocsMatchCodeTests.cs, finding the repo root the same way) that scans src/MCP/Core/src, src/Tray/Tray/src and src/Bridge/src and fails on the code tokens IdeInstanceRouter. or VsInstanceRegistry. outside IdeBridgeClient.cs (ignore comments and cref; external/ is allowed), and on new IdeInstanceBridge( outside the composition roots (McpServiceCollectionExtensions and the Tray start-up). Run the lite gate (.claude/reference/lite-gate.md), then merge the branch into local wip; do not push wip.
