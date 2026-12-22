# VS extension install and NuGet updates through the IDE bridge
State: implementing
Change: Folded the Sonnet review of all 7 units and the person's four answers (pending VSIXInstaller accepted, update filters, start VS empty, one chosen instance).
Branch: feat/ide-packages
Worktree: F:/source/McpBridge-wt/ide-packages

## Units

### Unit 1: Spike: prove the VS APIs, references and timings
Status: done
Review: model=sonnet prompt=efdccee59839
Sonnet review, folded into the unit: [high] APIs need code inside devenv; use a throwaway VSIX in the Exp hive with cleanup. [high] Time against the 60 s bridge limits. [medium] Version-specific install is IVsPackageInstaller; references must build in CI; VSIXInstaller result unknown; more CPM cases. [low] Partial failure holds the unit.
Commit: ee0732d1

Person's decisions for the whole plan: any VS extension installs or updates through the bridge; NuGet updates apply through VS, plan then confirm; no VS open means open it (extension add with no solution starts VS empty); VS Code uses the standalone CLI path; if only VSIXInstaller works, report 'pending until VS closes'; update plans include everything with a package filter and a no-new-major option; with several VS instances the caller picks one. Default: helpers reference only Common and get an IDE seam that MCP.Core implements over IIdeBridge.

Build a throwaway VSIX under F:\scratch that runs in the experimental hive (/rootsuffix Exp), plus a tiny test VSIX installed only into that hive; uninstall both afterwards. Ask before touching the normal hive.
Prove: (a) IVsPackageInstaller.InstallPackage (version specific; IVsPackageInstaller2 only installs latest) on a plain SDK project, a CPM solution with two projects sharing a version, VersionOverride, multi-target conditional versions, and net48; which files change, which thread it needs, downgrade and license prompts. (b) SVsExtensionManager install versus VSIXInstaller started from VS with /instanceIds: when it applies, what result is knowable. (c) The references build locally and as CI builds the VSIX (no HintPath into a VS install without saying so; NuGet with ExcludeAssets=runtime). RestoreEventsBridge.cs is excluded from compile, so it is not proof. (d) Time restore plus install against the 60 s limits (BridgeServer.cs:205, IdeInstanceRouter.cs:35).
Failing check first: old version present, test VSIX absent.
Files: docs/ide-bridge.md (findings section), F:\scratch only otherwise.
Done: findings name the APIs and the call shape (one item per call or job id with polling). If CPM or net48 alone fails, or no extension path works, set the unit held and ask.

### Unit 2: IdeHelpers: packageUpdate action off the UI thread
Status: done
Review: model=sonnet prompt=fc1bb16a5738
Sonnet review, folded: [high] Do not block the UI thread (BridgeHost.cs:274); 60 s timeout would spend the token mid-install. [medium] ExcludeAssets=runtime; docs test lives in the superproject so bump the pointer here; test through a pure batch seam; define restore wait and project matching.
Commit: 7d49d821

Submodule branch with the superproject branch name, from its wip.
Failing tests first, on a pure PackageUpdateBatch with an installer seam: empty list refused, unknown project per item, one failure does not stop the rest, restore failure or timeout reported.
Files: IdeHelpers.Vs/PackageActions.cs, PackageUpdateBatch.cs, IdeActions.cs (keep a plain "packageUpdate" => dispatch line, DocsMatchCodeTests reads it), Installer/Core BridgeHost.cs (async route: Invoke runs on the UI thread at BridgeHost.cs:274, never block it on solution load or restore), Vs csproj, source.extension.vsixmanifest prerequisite if needed, docs/ide-bridge.md.
Projects are matched by full path, including inside solution folders. Use unit 1's call shape so a long run cannot time out with the token spent; test the timeout path.
Bump the submodule pointer in this unit (the docs test is in the superproject).
Done: tests green and the VSIX builds. The real-instance check is in unit 7.

### Unit 3: IdeHelpers: extensionInstall action
Status: done
Review: model=sonnet prompt=c08e33b0cdf8
Sonnet review, folded: [high] Reply must cover a pending VSIXInstaller result (person accepts pending). [medium] Own extension id, per-machine and license cases, lower version, 60 s limit. [low] Installer-throws and update tests.
Commit: c0b6da80

Failing tests first through an installer seam: missing or non-.vsix path, installer throws, already installed or lower version, per-machine or license-prompt case returns an error, updating an existing extension, and the bridge's own extension id is reported as needing VS to close (never uninstalled from under itself).
Files: IdeHelpers.Vs/ExtensionActions.cs, IdeActions.cs, BridgeHost.cs if async is needed, csproj, docs/ide-bridge.md.
Reply {ok, pending, restartRequired, error} with the API from unit 1; pending covers VSIXInstaller, whose result is unknown until VS closes. Never close or restart VS.
Bump the submodule pointer. Done: tests green and the VSIX builds.

### Unit 4: PackageHelper: plan and apply behind an IDE seam
Status: done
Review: model=sonnet prompt=9f21c22100f5
Sonnet review, folded: [high] CPM version conflicts across .NET majors; multi-target duplicate items. [medium] CPM file effect checked in unit 7; stale plan recheck; partial failure. [low] Skipped items returned; dotnet list fallback. Person chose: all packages with filters.
Commit: 3f3cd09d

Failing tests first: items grouped by package under CPM, taking the lowest allowed version and noting the conflict (net8 plus net10); multi-target net48+net10 yields one item per project and package; package filter and no-new-major option; chosen null returned as skipped with its Note; confirm rechecks current versions and refuses a stale plan; unknown or reused token runs nothing; one failed `dotnet add` or a mixed seam result continues and reports each item; VsCode target runs `dotnet add <project> package <id> --version <v>` (assert arguments); a project that breaks `dotnet list` falls back per project as OutdatedReport.cs does.
Files: PackageHelper/src/PackageApplyService.cs, IPackageIde.cs, Strings.resx.
Done: PackageHelper tests green; only Common referenced.

### Unit 5: MCP: package_update_plan and package_update_confirm
Status: done
Review: model=sonnet prompt=1327b96f24ca
Sonnet review, folded: [high] SelfTest.md method names; FindBySolution can return VS Code. [medium] Opener returns before restore and as JSON; injection seams and token store; preference read from root. [low] More error-case tests; token binds root and target.
Commit: 6dbbef4f

Failing tests first through injectable seams (bridge, launcher, long-lived token store; PackageTools is static today): plan returns items and token and edits nothing; token binds root and target; target is ide argument, else the preference read from root (not the server cwd), else VisualStudio; only VisualStudio instances count (FindBySolution can return VS Code, VsInstanceRegistry.cs:83) and calls pass ide=VisualStudio; no instance opens the solution with IdeSolutionOpener (parse its JSON ok, filtered to VS) then calls the action; open failure returns the error and runs no dotnet; VsCode never opens VS; unknown ide, no or several solutions, two matching instances, bridge timeout; unrestored solution names package_restore.
Files: MCP/Core PackageTools.cs, IdeSolutionOpener.cs (VS filter), adapter, Strings.resx, registration and tags (confirm is DangerousTool), PackageHelper/src/SelfTest.md (both method names), docs/ide-bridge.md, mcp-tools.md.
Done: MCP.Core tests green including DocsMatchCodeTests and SelfTestCoverageTests.

### Unit 6: Extension add through the bridge
Status: done
Review: model=sonnet prompt=a08612f41667
Sonnet review, folded: [high] No root and no VS (person: start VS empty); confirm must be DangerousTool. [medium] --force test, local path handling and hash, several instances (person: one, chosen), old tests and strings. [low] restartRequired field.
Commit: a7013651

Failing tests first: extension_add_confirm is DangerousTool (it is SafeTool today and would run any local .vsix); VisualStudio confirm calls the seam, not VSIXInstaller.exe; Marketplace id or local .vsix path, with a hash recorded at plan time and rechecked; missing file; VsCode with a path; VsCode command is `code --install-extension <id> --force` and plan shows it; no instance and a root opens that solution, no root starts VS empty and waits for its bridge; one instance is used, several return the list and require instancePid or edition; AddResult carries pending and restartRequired.
Files: ExtensionsService.cs, Models.cs, IExtensionIde.cs, Strings, ExtensionTools.cs, a devenv start without solution in the launcher, ExtensionsServiceTests (replace the VSIXInstaller cases), VsixInstallerLocator and its tests (delete if unused), SelfTest.md, docs, mcp-tools.md.
Done: ExtensionsHelper and MCP.Core tests green.

### Unit 7: Merge, install and check in real IDEs
Status: pending
Review: model=sonnet prompt=055ee6d84b8a
Sonnet review, folded: [high] Merge into wip before building and installing; the MCP server must also be rebuilt and installed. [medium] Ask before changing the real VS; failure-case checks; pointer bump moved to units 2 and 3. [low] Expected diffs stated.

Order (CLAUDE.md): lite gate, merge into local wip, then build and install from wip. Ask the person first: it needs VS closed, changes Community and Insiders (scripts/update-vs-extension.ps1), and installs a rebuilt MCP server/shim, which restarts this chat's server.
Checks on a throwaway CPM solution: VS closed (opens), VS already open, VS Code open on the same solution, ide=VsCode (no VS), a net48 project, one failing item, a multi-package run over 60 s; only Directory.Packages.props changes for a CPM update. Extension add of a test VSIX: with and without VS running, then check the installed version after restart and uninstall it. Run each new tool once through the bridge.
Done: results recorded in the plan and docs/features.md updated.

Results (2026-12-22), extension add still open:

- Installed from local wip: VS extension 0.1.2101 (both VS 18 instances) and the server package.
- Passed on a throwaway CPM solution with a net48 project: VS closed (opened it), VS already open, VS Code open, ide=VsCode, package filter, noNewMajor, stale plan refused, one failing item reported while the rest applied. Only Directory.Packages.props changed.
- Found and fixed: a solution with a .NET Framework project threw on the gzip NuGet registration reply.
- Changed at the user's request: the extension add prompt shows name and description and offers only Allow or Deny. `ApprovalSubject` gives any tool the same prompt.
- Extension add passed with VS closed (started VS empty) and already open: 1.0.0 installed, then updated to 1.1.0, both applied after VS closed. A hand-zipped VSIX is refused as invalid.
- With several instances the tool asks for instancePid. An instance that does not answer the bridge in time fails the add.
- Not done: uninstall of the throwaway McpBridgeE2e.Throwaway.7f3a (VSIXInstaller exit 2004 while another VS was open), and a run over 60 s.
