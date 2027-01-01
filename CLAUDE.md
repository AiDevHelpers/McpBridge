# McpBridge

## Transport

The server speaks streamable HTTP only. Stdio exists only in the shim (`AiDevHelpers.MCP.Shim.exe`), which relays to HTTP. Do not add stdio to the server; a tool that needs an approval channel refuses when none exists.

## Branches

All new work branches from `wip`. Finished work goes straight to `wip`: merge the branch into local `wip`, with no pull request, unless the user asks for one. Do not branch from or merge into `main` or `dev` unless the user approves that step.

If the main checkout (the repo's base folder) is on `wip`, the merge into `wip` may be run there, fast-forward preferred; the worktree rule does not block it.

When implementing an approved plan and a unit finishes (lite gate green), merge that unit's branch into local `wip`, without asking and without a PR. Push the unit's own branch too.


Branch cleanup (on request, or a sweep of stale branches): use the git tools (`git_plan` then `git_confirm`: merge, delete_branch, worktree_remove). For each local branch with commits not in `wip`, merge it into local `wip` (no push), stopping on a conflict. Then delete branches that are in `wip` and whose worktree is clean. Raw `git` only when the tool errors, logged in dogfood.md. Remote branch deletes still need the user's yes.

Before testing a build (installing the shim, service, tray or an extension), get the change into local `wip`, then build and install from `wip`, not from a feature branch or a local build output.

The folder a chat opens on is the repo's base (its main worktree). Do not switch it to another branch; make work branches with `git_plan` `worktree_add` (no `path`), which puts them under the configured worktree root (`worktreeRoot` in `.aidevhelpers/repo-rules.json`, else `worktree.root` in the global settings). A base-folder branch change asks at High.

## Dogfood the aidevtools MCP tools

This repo builds the aidevtools MCP server and the VS/VS Code bridge. Use them for your own work here.

- Required: `mcp__aidevhelpers__*` for build, clean, test, publish, lint, format, debugging, build/test output and git and gh writes (`git_plan`, then `git_confirm`). Raw `dotnet`, `pwsh` or shell only where no tool covers the step.
- Before each commit run the lite gate (`.claude/reference/lite-gate.md`). Before a PR to `dev` or `main` run the full gate (`.claude/reference/full-gate.md`).
- Check a change in the real IDEs through the bridge (`ide_launch_instance`, `ide_list_instances`, `terminal_session`), not only unit tests.
- Tpm tests (elevated), Test Explorer use, and extension install (one installer run, `scripts/update-vs-extension.ps1`, check Community and Insiders): see `.claude/reference/dogfood-notes.md`.
- When a tool is missing, broken or worse than the raw command, add a row to the gaps table in `~/.claude/docs/dogfood.md` (tool, gap, manual step, candidate tool, repo, date), then use the fallback. Never fall back silently.
- Running `AiDevHelpers.MCP` processes lock the output files. Close them yourself before a build; the gate never stops a process.
- When a tool is added, list it in `docs/ide-bridge.md` (`DocsMatchCodeTests` fails until it is) and name it in `src/Common/src/Resources/mcp-tools.md`, so the team knows it exists. Run it once through the bridge before the PR so the dogfood run covers it.

## Elevated scripts

Any script that runs elevated (UAC) must check its own SHA-256 against a committed pin before it does anything. `scripts/gate-tpm.ps1` is the model: `scripts/gate-tpm.sha256` holds the pin, and `-WritePin` accepts a reviewed change. Do not add an elevated script without a pin.

A new worktree of a registered repo is registered by the broker with no prompt; approve its scripts with `scripthelper approve-all <worktree> --approved-in-chat` (one UAC) after the person's yes in chat. `gate-tpm.ps1` runs through the broker, not its own UAC.

`scripthelper register`, `approve`, `approve-all` and `tools` open a UAC window that cannot ask anything and closes in 10 s. Never start one without `--approved-in-chat`, and never before the person said yes in chat (AskUserQuestion, naming the exact command and scripts). "needs a yes in chat first" or "approval declined" in that window means the flag or the yes was missing: ask, then rerun with the flag. Script arguments go after `--`: `scripthelper run <repo> <script> -- -SourceFolder <dir>`.
