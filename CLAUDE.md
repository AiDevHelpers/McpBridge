# McpBridge

## Branches

All new work branches from `wip`. Finished work goes straight to `wip`: merge the branch and push `wip` directly, with no pull request, unless the user asks for one. Do not branch from or merge into `main` or `dev` unless the user approves that step.

When implementing an approved plan and a unit finishes (lite gate green), merge that unit's branch into `wip` and push `wip` directly, without asking and without a PR. Push the unit's own branch too.

Before testing a build (installing the shim, service, tray or an extension), get the change into `wip` and push it, then build and install from `wip`, not from a feature branch or a local build output.

## Dogfood the aidevtools MCP tools

This repo builds the aidevtools MCP server and the VS/VS Code bridge. Use them for your own work here.

- Required: `mcp__aidevhelpers__*` for build, clean, test, publish, lint, format, debugging, build/test output and git writes (`git_plan`, then `git_confirm`). Raw `dotnet`, `pwsh` or shell only where no tool covers the step.
- Before each commit run the lite gate (`.claude/reference/lite-gate.md`). Before a PR to `dev` or `main` run the full gate (`.claude/reference/full-gate.md`).
- Check a change in the real IDEs through the bridge (`ide_launch_instance`, `ide_list_instances`, `terminal_session`), not only unit tests.
- Tpm tests (elevated), Test Explorer use, and extension install (one installer run, `scripts/update-vs-extension.ps1`, check Community and Insiders): see `.claude/reference/dogfood-notes.md`.
- When a tool is missing, broken or worse than the raw command, add a row to the gaps table in `~/.claude/docs/dogfood.md` (tool, gap, manual step, candidate tool, repo, date), then use the fallback. Never fall back silently.
- Close running `AiDevHelpers.MCP` processes by PID before a build; they lock the output files.

## Elevated scripts

Any script that runs elevated (UAC) must check its own SHA-256 against a committed pin before it does anything. `scripts/gate-tpm.ps1` is the model: `scripts/gate-tpm.sha256` holds the pin, and `-WritePin` accepts a reviewed change. Do not add an elevated script without a pin.

A new worktree of a registered repo is registered by the broker with no prompt; approve its scripts with `scripthelper approve-all <worktree> --approved-in-chat` (one UAC) after the person's yes in chat. `gate-tpm.ps1` runs through the broker, not its own UAC.

`scripthelper register`, `approve`, `approve-all` and `tools` open a UAC window that cannot ask anything and closes in 10 s. Never start one without `--approved-in-chat`, and never before the person said yes in chat (AskUserQuestion, naming the exact command and scripts). "needs a yes in chat first" or "approval declined" in that window means the flag or the yes was missing: ask, then rerun with the flag. Script arguments go after `--`: `scripthelper run <repo> <script> -- -SourceFolder <dir>`.
