# Repo management and find_repo

Date: 2026-12-15. Branch: feat/repo-management (from wip).

## Decisions (from the user, 2026-12-15)

1. A chat that works in a git folder adds that repo. The setting `repos.autoAdd` is `auto` or `ask`; default `auto`.
2. The machine's main source folder is a global setting, `repos.mainSourceFolder`, set with a folder picker in tray Settings. When unset, use the first Windows Dev Drive found; if none, leave it unset.
3. No redundant copies: find and reuse an existing checkout; never re-clone a repo already known.
4. `find_repo` searches, in order: the recorded repos, then the main source folder recursively. If the main source folder is unset, it asks the caller for one.
5. The MCP server learns a chat's repo from the repo path a tool call passes in (a successful call records it). It does not use client roots.

## Review findings folded in (Sonnet review, 2026-12-15)

- No clone tool exists. The only creator of a checkout is `worktree_add` (`SourceControlService.cs:270`). A worktree is a deliberate second checkout, so a no-copy guard does not belong on it. Unit 6 is held for a decision (see Open questions).
- Repo-aware tools (take `repoPath`): `GitStatus`, `GitReleaseReady`, `GitDiff`, `DiffSummarize`, `PlanGit`, `GitPlan`, `PrChecks`, `CiFailure` (`SourceControlTools.cs`), and `GhPr`, `GhIssue`, `GhRun`, `GhWorkflow`, `GhRelease`, `GhRepo`, `GhLabel`, `GhSearch`, `GhPlan` (`GitHubTools`). `GhPlan` and `RunRead` only check that the folder exists.
- The auto-add hook is one shared hook, not per-tool edits. It resolves the repo root with `RepoSettingsFile.FindRepoRootFromFolder` and requires a `.git` marker. A worktree path maps to its main checkout, so the registry does not fill with worktrees.
- `IndexerSettingsFile.AddRoot` is static and non-atomic across the tray and the server (read-modify-write, no lock). Add a lock or a file mutex before auto-add writes it.
- Roots are read only at server start (`reloadOnChange: false`, tray shows `IndexerRestartNote`). Auto-add does not index live. What "indexed" means is held for a decision (see Open questions).
- `RecentRepos` is shipped (`StatusWindow.Settings.cs:25-39`, `TrayApp.cs:68`, `Tray/tests/RecentReposTests.cs`). Replacing it means rewiring the recent-repos dropdown; that is part of unit 2.
- `worktree.root` stays unchanged (global-only, overridden by repo-rules `worktreeRoot`). `repos.mainSourceFolder` is a different concept. `worktree.root` is not searched by `find_repo`.
- Settings: `repos.autoAdd` is a value key (`auto` or `ask`), not a bool toggle. The main source folder is a global text value, added the way `WorktreeRoot` is: `SettingKeys` const, `ValueKeys`, `SettingsResolver.GlobalText`, and `GlobalSettingsForm.NotOnForm`. The folder picker is its own control (the form handles toggles and text only).
- Dev Drive: detect with `DriveInfo` (a ReFS volume) behind a detector seam. Do not use `fsutil devdrv query` (needs elevation on some builds).
- `find_repo` skips a `.git` file only when it is a worktree pointer. Submodules also use a `.git` file, so both must be handled.

## Assumptions to verify in unit 1

- Dev Drive: a ReFS volume with the Dev Drive flag, detected with `DriveInfo`. The drive F: is the candidate on this machine.
- Repo-aware tools are the list above; confirm the list in unit 3.

## Answers (2026-12-15)

- Unit 6: add a clone action. It checks the registry first and returns an existing checkout of the same remote instead of cloning.
- Registry: stored in the settings repository (the machine-wide global settings file under `%ProgramData%\AiDevHelpers`, read through `SettingsResolver`), as a list value. Not a separate `repos.json`. Read as "use the settings repository": confirm in review if that was not meant.
- Indexing after auto-add: the indexer reloads roots live. The coordinator must add and remove roots at runtime; this replaces the restart-needed approach.

## Units

Each unit: failing test first (record the red run), then the change, then the lite gate, then commit on the unit branch and merge into local wip.

### Unit 1: main source folder setting and default
- Add `repos.mainSourceFolder` to `SettingKeys` (global, text) with a `DevDriveDetector` seam.
- Red test: with a fake detector returning `F:\`, the default is `F:\`; with none, unset.
- Tray Settings: folder picker bound to the key (`ScopeBox` global only).

### Unit 2: repo registry
- `RepoRegistry` store at `%LocalAppData%\AiDevHelpers\repos.json`: Add (dedupe, case-insensitive), Remove, All, Indexed flag.
- Replaces the earlier `RecentRepos` ProgramData file (that file was never shipped as a contract; the new file is the only one).
- Red test: as RecentRepos tests (order, dedupe, survives restart), plus remove and indexed flag.

### Unit 3: auto-add on repo-aware tool calls
- A successful tool call with a repo path calls `RepoRegistry.Add`.
- `repos.autoAdd = auto`: also `IndexerSettingsFile.AddRoot` and mark indexed.
- `ask`: record as pending; the tray shows it (unit 4).
- Red tests: auto adds root; ask leaves root unchanged and lists it pending; failed call adds nothing.

### Unit 4: tray Repos page
- New tab: list (path, branch, indexed), add (folder picker), remove, indexed toggle, pending prompts when `ask`.
- Red test: view model over a fake registry.

### Unit 5: find_repo tool
- `find_repo(name, folder?)`: match registry first; else search the main source folder (or `folder` if given) recursively for `.git` roots whose folder name matches; no main folder and no `folder` returns `needsFolder`.
- Search skips `node_modules`, `bin`, `obj`, and any folder with a `.git` file that is a worktree pointer (report the main checkout).
- Red tests in temp dirs: registry hit; recursive hit; miss; unset returns `needsFolder`.

### Unit 6: no-copy guard
- Clone and worktree tools check the registry (and find_repo) for an existing checkout of the same remote and return it instead.
- Red test: second clone request of a known remote returns the existing path and creates nothing.

### Unit 7: live check
- Build the tray and MCP from local wip; check the Repos page, the picker, and find_repo through the bridge.

## Open after review
- The chat-to-repo path depends on tool calls. A chat that never calls a repo tool adds nothing.