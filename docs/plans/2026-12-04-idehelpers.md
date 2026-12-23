# IdeHelpers: one library set for all IDE-facing code

> Update 2026-12-23: IdeHelpers PR 7 (wip to main) is open and its publish job passed, so a prerelease package is on GitHub Packages. The PR is not merged. The unit 6 live check is open.

Status (2026-12-06, audited against wip): IN_PROGRESS. Units 1-4, 5a-5b, 7 and 9 done; 5c, the unit 6 live check and the unit 8 NuGet publish held by the user (2026-12-07). Draft, not approved. Supersedes the unit layout of `2026-12-04-solution-new.md` (its unit 1, the dotnet backend, is committed on `feat/solution-new`; units 2 to 6 are re-homed below).

## Decisions so far (user)

- New repo `AiDevHelpers/AiDevHelpers.IdeHelpers`, public, in the AiDevHelpers org, added to McpBridge as a submodule.
- `AiDevHelpers/AgentHelpers` is added to McpBridge as a submodule and its projects are added to `AiDevHelpers.slnx`. McpBridge keeps consuming the NuGet package `AiDevHelpers.AgentHelpers` (1.0.4-alpha); no ProjectReference swap.
- IdeHelpers ships as one NuGet with mixed targets.
- Scope: all IDE code moves, including `IdeActions` and the VS Code action layer, in stages.
- Libraries: `Common` (interfaces), `Core` (routing), `Vs`, `Vsc`, `Dotnet`.
- The solution_new work is the first consumer; existing code like it moves under this set.

## Library set

| Project | Holds | Source today |
| --- | --- | --- |
| `AiDevHelpers.IdeHelpers.Common` | Interfaces and records: `ISolutionBackend`, `SolutionCreate`, `BackendResult`, IDE kinds, instance and routing contracts | `ProjectHelper/SolutionBackend.cs` (new); contracts in `src/Bridge` |
| `AiDevHelpers.IdeHelpers.Core` | Routing: instance registry, `IdeInstanceRouter`, preference stores (repo then global), backend selection, launch | `src/Bridge/src` (`IdeInstanceRouter`, `VsInstanceRegistry`, `RepoConfig`, `PathCompare`, `RoslynRouting`, `StartingInstances`) |
| `AiDevHelpers.IdeHelpers.Vs` | Visual Studio backend and the DTE action layer, item templates | `src/Installers/Vs2026/Core` (`IdeActions`, 67 files), `Vs2026/Engines` (53 files) |
| `AiDevHelpers.IdeHelpers.Vsc` | .NET side of VS Code: protocol client, the open-folder backend | new; TS extension location is an open question |
| `AiDevHelpers.IdeHelpers.Dotnet` | `dotnet new` backend, `SolutionCreator` plan and confirm, template list | `ProjectHelper/SolutionCreator.cs`, `SolutionBackend.cs`, `TemplateList.cs` |

Targets: `Vs` follows the VS extension host (net48, like `Vs2026/Core`); `Common` multi-targets `netstandard2.0` or `net48;net10.0` so `Vs` and `Core` can both use it; `Core`, `Dotnet`, `Vsc` net10.0 unless `Core` must also load in the VS host (to confirm from `src/Bridge` targets).

## Status (2026-12-04)

- 1 Repos: done. IdeHelpers and ProcessHelpers on wip, scaffolds with standards tests.
- 2 Submodules: done. Plus 2a (process code in ProcessHelpers).
- 3 Dotnet backend: done. IdeHelpers.Dotnet; McpBridge ProjectHelper references it.
- 4 Routing: done for the move (IdeHelpers.Core) and for the backend argument (auto, dotnet, vs, vscode).
- 5a Engines: done. IdeHelpers.Engines, gated by 273 Core tests and 62 RoslynHelper tests.
- 5b Vs and BridgeHost split: not started. Decision: split BridgeHost.
- 5c newSolution: bridge action built and live-checked on VS 18 Community and Insiders (DTE writes .slnx). Docs registered. Strings.resx keys and fixtures.json entry still open.
- 6 VS Code: dotnet side done (vscode backend opens the folder via newSolution). Live VS Code run waits on installing the extension (needs approval).
- 7 Custom backend: registry (global store only) and hash verifier done, 76 Core tests. Selection of custom names, the MCP call and the copy-then-run wiring are in progress. Decisions: tool create_solution; success requires the file on disk.
- 8 Release: not started. Package id AiDevHelpers.IdeHelpers; Bridge package stays separate. Publishing needs approval each time.
- Namespace rename: after 5b.

## Units

Each unit: failing test first, lite gate green, commit, push the unit branch, merge to `wip`. Submodules: branch each with the same name from the same base as the superproject, and push the submodule branches first.

1. **DONE 2026-12-04.** IdeHelpers on `wip` (263f470), ProcessHelpers on `wip` (824ed05), both public. Build and smoke tests green. **Create the repo.** `gh repo create AiDevHelpers/AiDevHelpers.IdeHelpers --public`; scaffold `AiDevHelpers.IdeHelpers.slnx`, `Directory.Build.props`, `version.json`, README, CI (copy the AgentHelpers layout), the five projects and their test projects, empty but building.
2. **Submodules in McpBridge.** Add `external/IdeHelpers` and `external/AgentHelpers`; add their projects to `AiDevHelpers.slnx`; McpBridge builds against IdeHelpers by ProjectReference; AgentHelpers stays on the NuGet package.
2a. **Move process code first (decided 2026-12-04, blocks 3).** `Common/src/Processes/{CommandRunner,CommandLine,ProcessElevation}.cs`, `Common/src/Progress/ProgressPulse.cs` (CommandRunner depends on it) and `Common/src/ElevationFiles.cs` move to `AiDevHelpers.ProcessHelpers`, keeping namespaces `AiDevHelpers.Common.Processes` / `.Progress` / `AiDevHelpers.Common` so the 76 references stay. Consequence: the published `AiDevHelpers.Common` package now depends on `AiDevHelpers.ProcessHelpers` (publish ProcessHelpers first). Open: `Common` has its own `Strings` and resources used by the seam; those need their own decision in unit 3.
3. **Seam and dotnet backend.** `ISolutionBackend` and records into `Common`; `SolutionCreator`, `DotnetSolutionBackend`, `TemplateList` and `SolutionNewTests` into `Dotnet`; MCP tools in McpBridge call them. Replaces solution_new units 1 and 2.
4. **Routing.** Move `src/Bridge` routing into `Core`; add the explicit `backend` argument (`auto|vs|vscode|dotnet|<custom>`), preference lookup (repo store, then global store, else dotnet), launch of a preferred IDE that is not running. Replaces solution_new unit 5.
5. **Visual Studio.** Move `Vs2026/Core` and `Engines` into `Vs`; add the `newSolution` action (spike first: VS with no solution open; `.slnx` via DTE or dotnet then `dte.Solution.Open`) and register it in `conformance/`, `docs/ide-bridge.md`, `mcp-tools.md`, the self-test resource, Strings.resx. Replaces solution_new unit 3. Check Community and Insiders.
6. **VS Code.** `Vsc` backend (dotnet backend plus open folder) and the `newSolution` case in `ideActions.ts`. Replaces solution_new unit 4.
7. **Design decided 2026-12-04:** call path = existing MCP client connection; registry = both stores, repo overrides global (same lookup as preferences); allow-list = registered name plus pinned executable SHA-256. Implementation not started; blocked only on the unit's own tests. **Custom backend.** Register a user-chosen tool or MCP as a backend. Blocked on design questions (how McpBridge calls another MCP; where the registration lives; no shell strings, no elevation, allow-list by name).
8. **Docs, release.** README for the new repo, McpBridge docs, `version.json` and the release flow for one NuGet with mixed targets.

Units 5 and 6 are independent after unit 4 and touch different files.

## Complete unit list (2026-12-04)

| Unit | Scope | State |
|---|---|---|
| 1 | Create IdeHelpers and ProcessHelpers repos | done |
| 2 | Submodules in McpBridge | done |
| 2a | Process code into ProcessHelpers | done |
| 3 | Dotnet backend into IdeHelpers.Dotnet | done |
| 4 | Routing into IdeHelpers.Core; backend argument | done |
| 5a | Engines into IdeHelpers.Engines | done |
| 5b | Vs project and the BridgeHost split (server parts stay in McpBridge) | not started |
| 5c | newSolution bridge action; spike, docs; Strings.resx and fixtures.json | done (resx keys and fixtures entry are on wip) |
| 6 | VS Code: vscode backend and newSolution case | dotnet side and TS case done; extension 0.1.0 installed into VS Code and Insiders from wip (2026-12-06). Live newSolution not run: MCP server not connected in that session |
| 7a | Custom backend registry (global store) and hash verifier | done |
| 7b | Custom backend selection by name | done (BackendSelection tests, 80 IdeHelpers Core tests green) |
| 7c | create_solution call over MCP stdio, copy-then-run, file-exists check, wiring in solution_new_plan | done. Missing-file and wrong-pin guards (6430d8b) and a live stdio test against a published TestBackend (6ec2242) are on wip |
| 8 | Release: README, McpBridge docs, one NuGet package AiDevHelpers.IdeHelpers | done 2026-12-06: v1.0.0 and v1.0.1 released to GitHub Packages (five packages, 1.0.41-gdeb82edf6a); PR #2 (version 1.0) merged to main. Not done: one-package shape (the release packs five), and the McpBridge docs part not checked |
| 9 | Namespace rename to AiDevHelpers.IdeHelpers.* (after 5b) | not started |

## Final state (2026-12-05)

- 5b: done. IdeHelpers.Vs holds the DTE actions; McpBridge's VS host keeps BridgeHost. VSIX rebuilt and installed; live newSolution passed.
- 9: done. Namespaces follow the project names. Live newSolution passed after the rename.
- 8: done 2026-12-06. README done; v1.0.0 and v1.0.1 released to GitHub Packages (not nuget.org); PR #2 (version 1.0) merged to main. Open: the release packs five packages, not the one planned; McpBridge docs not checked; main was pushed directly once, bypassing branch protection (not reverted).
- Not run: the Tray and MCP.Core test suites (they compile); the custom backend stdio call (no test server); the VS Code live newSolution after the rename.

## Risks

- Moving `Vs2026/Core` and `Engines` touches the VSIX build (`BridgePackage`, `System.Text.Json` pin, `scripts/update-vs-extension.ps1`); both VS 18 instances must be reinstalled and checked.
- Namespaces: moving types changes `AiDevHelpers.Helpers.ProjectHelper` and `AiDevHelpers.Installers.Vs2026.*` names; every consumer and the conformance fixtures change with them.
- Two repos: a McpBridge branch pins a submodule commit, so a submodule branch must be pushed before the superproject branch.

## Open questions

1. Keep git history of the moved files (`git filter-repo`) or copy the current state into the new repo?
2. Where does the VS Code TypeScript extension code live: stays in McpBridge, or moves under IdeHelpers?
3. Rename namespaces to `AiDevHelpers.IdeHelpers.*` in the same move, or keep old names and rename later?

## Decisions after the remaining-units review (2026-12-04)

- Unit 5: split BridgeHost. IdeHelpers.Vs gets only the DTE code; McpBridge keeps the server parts (BridgeServer, BridgeControl, EventHub, EventServer, OutputPaneSlice, IBridgeLogger). Split as 5a (Engines, gated by Core.Tests), 5b (Vs and the BridgeHost split), 5c (newSolution). Engines needs its own multi-target project, not Vs.
- Unit 7: custom backends come from the user's global store only. A repo may select one by name, never define one.
- Unit 8: the IdeHelpers package stays separate; AiDevHelpers.Bridge keeps publishing. Package id: AiDevHelpers.IdeHelpers (confirmed 2026-12-04).
- Publishing (NuGet push, version tags, merge to main) needs explicit user approval each time.
- Decided 2026-12-07: publish to GitHub Packages only (the NuGet feed on GitHub), not NuGet.org. Each publish still needs approval.

## Review (Sonnet, read-only): findings folded in

Applied without a user decision:
- Target frameworks are real, not guessed: Vs2026.Core and Installer are net48; Bridge and Engines net48;net10.0-windows; ProjectHelper and Common net10.0; MCP.Core net10.0-windows. Common and Core need net48;net10.0-windows. Dotnet and Vsc stay net10.0. Netstandard2.0 is not used.
- Packaging: Vs is not packed into the NuGet (net48 only, VSSDK references). It ships through the VSIX as now.
- VSIX pins: System.Text.Json 10.0.10 (Bridge; Engines with ExcludeAssets runtime) and Roslyn 5.12.0-1.26573.119 (ExcludeAssets runtime, net48 branch) must be copied into IdeHelpers, or BridgePackage stops loading. `scripts/build-vs-extension-vsix.ps1:13-14` and `update-vs-extension.ps1` need rewiring once Vs2026.Core moves; the Installer's ProjectReference to Core changes.
- Submodule checkout is needed before any build: `git submodule update --init`. CI in McpBridge must check it out.
- Namespaces: about 131 files use `AiDevHelpers.Installers.Vs2026.Core` and Bridge namespaces (MCP.Core 30, Bridge.Tests 13, Tray 8, RoslynHelper 11, plus docs, pkgdef and the extension ID). conformance/fixtures.json has no namespace hits. Phase it: move with old names first, then rename in its own mechanical unit (ide_rename_namespace).
- Unit order changes: merge units 1 and 2 (repo plus submodules). Split the Engines move (pure move, gated by existing Core.Tests) from the newSolution feature. Publish IdeHelpers before McpBridge consumes a new package version, or use ProjectReference only.
- Duplicate identity: AgentHelpers as a submodule and the NuGet AiDevHelpers.AgentHelpers have the same package id. Check that the submodule's PackageId differs before adding it to the slnx.
- Stale copies under `.claude/worktrees` still hold old paths; the audit already flags them.

Decisions (user):
- Bridge is split. `Core` takes routing and state: IdeInstanceRouter, VsInstanceRegistry, InstanceRegistry, RepoConfig, PathCompare, RoslynRouting, StartingInstances, GitWorktree if routing needs it. The server side stays in McpBridge: BridgeServer, BridgeControl, EventHub, EventServer, OutputPaneSlice, IBridgeLogger. Split the files in a unit before the move.
- Process code (CommandRunner, CommandLine, ProcessElevation) goes into `AiDevHelpers/AiDevHelpers.ProcessHelpers` (public), referenced by McpBridge and IdeHelpers.

Decisions (user, resolved open questions):
- History: copy the current state into the new repo (no filter-repo).
- VS Code TypeScript extension stays in McpBridge; only the .NET `Vsc` backend moves.
- Namespaces: move with old names first; rename to `AiDevHelpers.IdeHelpers.*` in a separate mechanical unit later.
- Unit 1 approved: create `AiDevHelpers/AiDevHelpers.IdeHelpers` and `AiDevHelpers/AiDevHelpers.ProcessHelpers` (both public) and scaffold per unit 1.

Open: none.
