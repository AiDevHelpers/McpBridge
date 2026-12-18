# Implement: Route all IDE calls through IIdeBridge with preferred-IDE resolution
Plan: docs/plans/2026-12-18-ide-bridge-interface.md
Worktree: F:\source\McpBridge-wt\ide-bridge-interface
Branch: feat/ide-bridge-interface

## Unit 1: Widen IIdeBridge

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

In src/MCP/Core/src/IdeBridgeClient.cs add to IIdeBridge: CallAsync overload with solutionPath, ide, instancePid; ListRunning() returning instance records (pid, ide, solutionPath, elevation). IdeInstanceBridge implements both over IdeInstanceRouter and VsInstanceRegistry. Add a FakeIdeBridge in MCP.Core tests. Tests first (TDD).

## Unit 2: Preferred-IDE resolution in the bridge

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

IdeInstanceBridge resolves the target: explicit ide or instancePid wins, then RepoConfig.PreferredIde(solutionPath) (.claude/aidevhelpers.json) to break a tie, then the router default. Failing tests first: tie with preferred set, tie without, explicit ide overrides preferred, explicit pid overrides both.

## Unit 3: Migrate IdeTools

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Inject IIdeBridge into IdeTools (about 110 call sites) and replace static IdeInstanceRouter.CallAsync calls. Register the bridge in McpServiceCollectionExtensions. Existing IdeTools tests keep passing against the fake.

## Unit 4: Migrate remaining MCP.Core callers

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

CodeWorkTools, CompletionTools, FixCodeTools, OutputTools, SourceControlTools, ProjectTools, IdeResetTools, IdeInstanceLifecycle, VsSolutionBackend, VsCodeSolutionBackend, ServerControlRuntime, BridgeSettingsService, EventAutoSubscribeService, RepoOpenService, DebugElevationGuard, VsBridgeKeySource, VsBridgeBufferSource, McpServiceCollectionExtensions:275. Replace IIdeLogBridge with IIdeBridge or make IdeLogBridge a thin adapter over it.

## Unit 5: Tray callers

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

TrayApp.cs lines 73 and 232 use IIdeBridge instead of the static router and registry (tray references MCP.Core internals: expose the interface from a shared project if it cannot see it).

## Unit 6: Guard test

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add an architecture test that fails when any file outside IdeBridgeClient.cs references IdeInstanceRouter or VsInstanceRegistry. Run the lite gate; merge the branch into local wip.
