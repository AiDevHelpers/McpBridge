## problem 2026-12-28 08:18
Flagged areas from the unit 1 review, to fold in before the next pass: lite changed-file mapping (ForEachChanged inputs and the rules for deleted, renamed, gitlink and unowned files); placeholder substitution and the covers comment placement; coverage rules per verb; submodule ownership (which projects the root update excludes); WorkingDirectory execution per step; the Installer MSBuild override; RepoRules behaviour for non-object JSON and bad values.

## goal 2026-12-28 08:18
The gate applies package updates itself, respecting each project's .NET major (net10 takes 10.x packages, not 11.x unless asked), one commit per package, and runs the lite or full checks over what changed. The gate's update step replaces the advisory outdated line.

## goal 2026-12-28 08:20
Decisions from the user: (1) Lite commits first, then runs: the package update and verify steps run after the commit, so a dirty tree is not a skip reason. (2) Full mode: build and test verify steps run for every submodule, per folder, on every run, not for one named .sln and not only for changed submodules.

## problem 2026-12-28 08:30
Pass 4 findings, to fold in before the next pass: router vs GateRunner updater ownership; verify step position per mode; failed-updater restore must be real code, not a fake; {msbuild} placeholder with vswhere locator; comma-list globs and {projectDir}; deferred VerifyAfterUpdate in test expectations; dirty check for every file the update writes (CPM props); GateRunner instance vs static; submodule base as the gitlink at the superproject base commit; empty-tree fallback without HEAD~1; lite-gate.md and CLAUDE.md "before each commit" edits; nothing-to-run on run results; exact full list assertion; full-gate.md casing mcp__AiDevHelpers__.

## problem 2026-12-28 08:37
Pass 4 findings (bef68268): paste the full literal lite block; select for PackageUpdate and verify even with a reference file; state when each changed-files base rule applies; add the lite commit item with refusal states and SHA report; define submodule commit order and pin handling; define interfaces and expansion in one unit; npm missing-script rule; prefix test over both reference files; exact expected lists for existing tests; nothing-to-run fixture; resx widening; one .slnx plus two .sln is .slnx wins; gate-plugins duplicate intent. User answers: lite skips the commit on wip, dev and main; the commit includes untracked files.

## problem 2026-12-28 08:45
Review pass 4 of unit 1 (recorded at 222d8927) found: the last two rewrites dropped earlier resolutions from 8b875d42 (lite commit placement, submodule base rule, failed-check commit rule, path= override claim rule, Plugins covers comments); the lite commit is described as expanding inside GateRunner, but expansion is in Plan; no submodule base rule, so a committed submodule change is undetectable; localization_sync_check gets a file path where it needs the folder, and its changed-only condition is wrong; string_scan lacks include=*.cs; external/Plugins* misses files inside the submodule and also matches external/PluginSample; the full order is stated three ways; VerifyAfterUpdate is not a Kind; the Plugin test line lacks --filter Category!=Tpm; the unit boundary omits ICommitter and the changed-files provider; stale lines 29, 37, 41 and 88 are unchanged. Open for the user: whether to reset the loop count and rebuild the unit 1 block from 8b875d42 plus these findings.

## goal 2026-12-28 08:59
Decision from the user: if a package update fails partway in lite or full mode, the gate restores every file it wrote and reports what was restored. Each repo's commits made before the failure are reported with their SHAs and undo commands.

