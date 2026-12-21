# Plan: one toolset path per session, chosen per repo with a server default

Branch: `feat/modelserver-file-edit`. Worktree: `F:\aidevhelpers\wip-worktree`.
Status: approved by the user 2026-11-28. Sonnet review done 2026-11-28; findings folded in below. Step 1 (merge) was already done: the branch is 0 behind and 26 ahead of `origin/wip`, and the toolset code was already built.

## Context
- The running aidevtools server is stale. The Claude config (`C:\Users\rsper\.claude.json`) starts `F:\aidevhelpers\wip\...\AiDevHelpers.MCP.exe` (built 2026-11-26).
- The branch is 126 commits behind `wip` and 10 ahead. It lacks `BridgeSettingsService` and `RepoSettings`. `wip` has `ModelServerTools` and `FileEditTools`.
- Direction: three toolset paths (VS 2026, VS Code, dotnet standalone). A session uses one path and does not bounce. The path is chosen per repo, with a server default. The caller always calls the same tool, and the MCP routes to the chosen path. No duplicate tools.

## Decisions
- **Paths:** `VisualStudio`, `VsCode`, `Standalone`. These extend the existing `preferredIde` values (`VisualStudio`, `VsCode`). No parallel enum.
- **Base first:** merge `origin/wip` into `feat/modelserver-file-edit` in the worktree. Nothing goes into `wip` yet.
- **Per-repo setting:** add `toolsetPath` to `RepoSettings` (`.aidevhelpers/settings.json`). Add it to `IdeToolsOptions` and `OverridableKeys`. `Resolve` copies fields by hand, so add the property in both places and test it. Do not add `.claude/aidevhelpers.json`.
- **Server default:** `IdeTools:ToolsetPath` in appsettings, or `IdeTools__ToolsetPath` in the environment. Read when the session resolves. `IOptions` is not live, so a change needs a restart.
- **Resolution order:** repo `toolsetPath` → server default → `Standalone`.
- **Security (user decision 2026-11-28):** server allowlist. The server config lists the paths a repo may pick. A repo file cannot enable `Standalone` unless the server allows it. Standalone enables `wsl run` and `container`, which run commands.
- **Lock:** keyed on `SessionId` in a `ConcurrentDictionary`, resolved in `AddCallToolFilter` (`McpServiceCollectionExtensions.cs`). When `SessionId` is null (stdio), use one process key. The HTTP host is shared, so a static lock would leak between chats.
- **Repo discovery (user decision 2026-11-28):** per call. Each call resolves the path from the repo it targets, so the path can change within one session. `file_edit` uses the current directory; most `ide_*` calls pass no `solutionPath`.
- **Routing per tool:**
  - `ide_*` tools keep their current routing. `IdeInstanceRouter` already uses `preferredIde` as a tie-break. `Standalone` only adds a value.
  - `file_edit` routes to `ide_find_in_files` / `ide_replace_in_files` on the IDE paths where that fits. Semantic edits have no IDE equivalent, so those cases refuse with the path name.
  - `container`, `wsl`, `model_server_*` are Standalone-only. One gate refuses on the IDE paths and names the path. No per-helper backend interface.

## Steps
1. Merge `origin/wip` into the feature branch. Resolve conflicts. Build and run tests on the merged branch first.
2. Read-only audit: list `ide_*` tools that overlap `file_edit`, `container`, `wsl`, `model_server_*`. Name the overlap with the AiDevHelpers server (`container_*`, `wsl_*`, `edit_file`).
3. Add `toolsetPath` to `IdeToolsOptions` and `RepoSettings`, plus the server allowlist, with resolver tests (precedence, invalid value refused, allowlist refusal, other keys kept).
4. Add the per-call path resolution in the call filter, with tests for the null-id and two-session cases.
5. Route the moved helpers as above. Refusal text through `Strings.Get`. Update `docs/Host-MCP`, `mcp-tools.md`, `docs/ide-bridge.md` and `DocsMatchCodeTests` in the same change.
6. Rebuild and restart with `scripts/update-aidevtools.ps1` from the merged tree. The script stops every `AiDevHelpers.MCP` process, which also ends other chats' servers. Check `AiDevHelpers.MCP.Http.exe` too. Point the Claude config at the new exe only with the user's yes.

## Verification
- Resolver: repo value beats server default, server default beats `Standalone`, allowlist and invalid values refused.
- Path per call: a call in another repo resolves that repo's path. Two sessions get separate paths.
- Each moved helper on `Standalone`. Refusal test on each IDE path where no equivalent exists.
- Lite gate: `lint_check`, `resx_check`, `string_scan`, `test_affected`. Full gate before any PR.
- Live: `/mcp` reconnect, `wsl` `status` returns kali-linux, `model_server_status` returns a result, no older `AiDevHelpers.MCP` process remains.

## User answers (2026-11-28)
- **Lock:** lock on the first call that finds a repo. A call that names a different repo (`root` or `solutionPath`) changes the lock and resolves the path again. A call that only falls back to the current directory keeps the lock. This replaces the per-session-only lock.
- **Allowlist:** an empty `AllowedToolsetPaths` means the IDE paths only. A repo cannot pick Standalone unless the server lists it.
- **model_server_status and model_server_capacity:** run on every path. Only `container` and `wsl` are Standalone-only.
- **Conflict:** `preferredIde` in `.claude/aidevhelpers.json` wins over `toolsetPath` in `.aidevhelpers/settings.json`.

## Done in this change
- `ToolsetPaths.Allowed`, `ToolsetSessionLock.Lock`, `ToolsetRepoDiscovery.LockFor`, `ToolsetRouting`, with tests. MCP Core 523/523.

## Open items
- Docs sync (step 5) and the live check (step 6) are not done.
