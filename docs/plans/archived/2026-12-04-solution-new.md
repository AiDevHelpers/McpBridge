# solution_new: dotnet, Visual Studio and VS Code backends

Status (checked against wip, 2026-12-06): IN_PROGRESS. Units 1-4 and 6 done; unit 5 partial (no launch of a non-running preferred IDE, no open-after-create). See Verification below.

## Verification (2026-12-05)

- Unit 1: `SolutionCreator` and `solution_new_plan` / `solution_new_confirm` on wip; `SolutionNewTests` in IdeHelpers.Dotnet.Tests.
- Unit 2: `ISolutionBackend` lives in IdeHelpers.Dotnet (not ProjectHelper as planned); `SolutionNewTests` drives it with a `RecordingBackend` fake.
- Unit 3: `VsSolutionBackend` calls `newSolution`; the bridge action is in IdeHelpers.Vs `IdeActions.cs`; registered in `conformance/protocol.md`, `conformance/fixtures.json`, `docs/ide-bridge.md`, `mcp-tools.md`. Not verified: the live VS 18 spike (Community and Insiders) that decides `.slnx` support.
- Unit 4: `VsCodeSolutionBackend` plus the `newSolution` case in `ideActions.ts`.
- Unit 5: `backend` argument and the repo, then global `preferredIde` read in `ProjectTools`. Not done: launching a non-running preferred IDE, and opening the solution in the IDE after create. The `backend` description still says "vs and vscode are not available yet", and `mcp-tools.md` lists only `dotnet` and `vs`.
- Unit 6: `CustomSolutionBackend` and `CustomBackendRegistry` on wip; `ProjectTools` routes a named custom backend.

## Goal

`solution_new_plan` / `solution_new_confirm` create a solution (`.sln` or `.slnx`, or a template from `project_types_list` with `type` solution). The backend follows the user's preferred IDE: Visual Studio through the bridge, VS Code through the bridge, or the .NET SDK (`dotnet new`) when no IDE is preferred or open. Creation goes through each IDE's own API, not hand-written files.

## Units

1. **dotnet backend (done).** `SolutionCreator` in ProjectHelper, tools `solution_new_plan` / `solution_new_confirm`, `type` option on `project_types_list`, tests in `SolutionNewTests`.
2. **Backend seam.** `ISolutionBackend` interface and the dotnet implementation live in ProjectHelper (it references only Common and PackageHelper). `SolutionCreator` keeps the plan check; create and rollback move behind the seam. The VS and VS Code implementations live in `src/MCP/Core` and call `IdeInstanceRouter.CallAsync` (as `IdeTools.cs` does). Tests drive the seam with a fake.
3. **Visual Studio backend.** First a spike in a live VS 18 (Community and Insiders): (a) is a VS with no solution open registered in `VsInstanceRegistry` and reachable by the router; (b) can `DTE.Solution.Create` + `SaveAs` write `.slnx`. New bridge action `newSolution` in `IdeActions.cs` (dispatch switch near line 399). If DTE writes only `.sln`, the action runs the dotnet backend for the file and then `dte.Solution.Open` (review finding 5). Register the action in `conformance/protocol.md`, `conformance/fixtures.json`, `docs/ide-bridge.md`, `mcp-tools.md`, the self-test resource, and Strings.resx.
4. **VS Code backend.** The matching `newSolution` case in `ideActions.ts`. VS Code has no solution API, so this is the dotnet backend plus opening the folder. **Blocked on a user decision** (see Decisions): keep it, or route VS Code to dotnet and drop the unit.
5. **Preference routing, in `src/MCP/Core`.** A new solution has no stored preference (`RepoConfig.PreferredIde` is keyed by an existing solution file). Rule: an explicit `backend` argument on `solution_new_plan` (`auto` default, `vs`, `vscode`, `dotnet`, or a registered custom backend from unit 6) wins; `auto` reads `preferredIde` from the repo settings store (`<root>/.claude/aidevhelpers.json`) first, then the global user store, else dotnet. When the preferred IDE is not running, confirm launches it (as `ide_launch_instance` does) and then creates through it. After creating through an IDE, the solution is opened in it (VS: `dte.Solution.Open`; VS Code: open the folder). The plan reports the backend it will use and whether it will launch the IDE.
6. **Custom backend ("I have a better MCP").** A user can register another tool or MCP as the backend and name it in `backend`. **Blocked on design questions** (how McpBridge calls another MCP server; where the registration lives); asked when units 2 to 5 are done. Unit 2's seam (`ISolutionBackend`) is built so this adds an implementation, not a rewrite.

## Review (Sonnet, read-only) folded in

Findings 1, 2, 3 and 5 are applied above. Finding 4 is the first step of unit 3. Finding 6 (VS Code parity is weak) reverses the user's request for VS Code parity, so it goes back to the user.

## Decisions

- VS Code backend: user chose dotnet backend plus opening the folder in VS Code. Unit 4 is unblocked.
- Backend override: yes, an explicit `backend` argument wins over the preference; the user also wants room for a custom "better MCP" backend (unit 6).
- Preferred IDE not running: launch it, then create through it.
- After create through an IDE: open the solution in it.
- Preference source for a new solution: repo settings store first, then the global store, else dotnet.

## Open points for the user

- Which VS API creates `.slnx` (the DTE `SaveAs` extension may only write `.sln` in the installed VS 18 build): to be confirmed in unit 3 by trying it in a live VS; if only `.sln` is possible, the VS backend creates `.slnx` by `dotnet new sln --format slnx` and opens it.
- Whether the VS Code backend should depend on the C# Dev Kit.

## Live checks, 2026-12-24

With no IDE running, `solution_new` launched Visual Studio (registered the new solution path; a second plan did not reuse that instance) and, for `vscode`, created the solution and opened VS Code. Done.
