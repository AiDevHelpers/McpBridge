# Resume: TokenSaver migration and toggles

Plan: `docs/plans/2026-11-29-tokensaver-migration-and-toggles.md` (revised after a Sonnet review). Read it first.

## State (2026-11-29)

| Unit | Status |
|---|---|
| 0 Classify and feasibility (GATE) | Not started. Next step. |
| 1 AiDevHelpers settings store | Not started |
| 2 Shared reader contract | Not started |
| 3 TokenSaver reads toggles | Not started |
| 4 Intercepts per unit 0 | Not started |
| 5 Move skills | Not started |
| 6 Clean up TokenSaver | Not started |
| 7 Verify | Not started |

Nothing is implemented. No PR is open (do not open one to `wip` unless the user asks).

## Where things are

- Plan branch: `plan/tokensaver-migration-toggles` (from `origin/wip`), pushed. Worktree: `F:\aidevhelpers\wip-worktree` (it was on `feat/modelserver-file-edit` before; that branch is untouched).
- Source repo: `F:\aidevhelpers\TokenSaver` (branch `add-root-version-json`, clean except untracked `.vs/`). Branch it with the same name as the target branch before editing.
- Dogfood: gap row "code migration" added to `~/.claude/docs/dogfood.md` and `~/.claude/docs/tool-backlog.md`. `manage_plan create` (TokenSaver) returned 0 steps for this task; do not rely on it.

## Decisions already made (user)

- Skills = instruction store plus a per-tool decision on TokenSaver MCP tools.
- Intercepts in scope: `ContextInterceptMiddleware`, `SimpleModelServerInterceptorService`, `DebuggerContextInterceptor`.
- Toggles live in the AiDevHelpers config; TokenSaver reads them.
- Hard move, no shims or fallbacks.
- Tool use: TokenSaver `edit_file` for code edits; AiDevHelpers `git_plan` then `git_confirm` for git writes (raw git was denied by the auto-mode classifier).

## First steps on resume

1. Unit 0, read-only, Haiku subagents (one per area, each told the repo path and read-only):
   - Classify every TokenSaver tool class (list in the plan) and instruction-store type: move, merge, stay, drop.
   - Settle homes for `ContextCleanerService`, `CalibrationService`, `InstructionOptimizerService`; the fate of `build_adaptive_context`; the debugger telemetry flow (`IDebuggerEventCapture` consumers).
   - Feasibility: a middleware in the AiDevHelpers server cannot see TokenSaver tool calls. Choose per intercept: keep in TokenSaver with toggle only, rebuild as AiDevHelpers-side behavior, or drop.
2. Write the table and decisions into the plan file, commit, push.
3. Ask the user to sign off (AskUserQuestion) before unit 1. Open questions to put to them: shared reader as NuGet package or documented JSON; `config_set` safety class.
4. Then continue unit by unit without asking whether to continue; finish, check and commit each before the next.

## Known facts to not re-derive

- `src/Helpers/ConfigHelper` is only a resolver and reader for external files; no settings store exists here.
- TokenSaver references AiDevHelpers only through the NuGet package `AiDevHelpers.AgentHelpers`; AiDevHelpers must not reference TokenSaver.
- Middleware order in TokenSaver `Program.cs` ~lines 100 to 114: EndpointAuth, DebuggerContext, FaultTracking, WorkspaceScope, AgentDetection, ContextIntercept.
- Real toggle keys today: `ContextHelperConfig.AutoIntercept` (default on), `CodeHelperConfig.AutoEnabled` (default off), plus `CalibrationService.ResolveAutoEnabled`.
- Contract docs: TokenSaver `TokenSaver.Host/docs/`; AiDevHelpers `docs/Host-MCP/`.
