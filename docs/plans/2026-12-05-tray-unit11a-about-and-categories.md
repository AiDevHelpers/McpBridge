# Unit 11a: About page and per-category tool policy

Replaces the "per-client scoped tokens" half of 11a (decided 2026-12-05). The server gets one mode per tool category; clients are not scoped. Branch `feat/tray-unit11a-about-categories`, from `wip`.

## Decisions (user, 2026-12-05)

1. A category has one of three modes: `allow`, `request`, `deny`. Server-wide; no per-client override.
2. `request`: every call asks on the tray, even inside workspace roots (bypasses the `ApprovalScope` auto-allow).
3. `allow`: the tool runs without a prompt, except the `ApprovalScope.CodeExecution` tools, which always ask. Review fix: `allow` keeps today's scope rule for `[DangerousTool]` tools, so a call outside the workspace roots still asks. `allow` is also the default, so a category left alone behaves as it does now.
4. `deny`: the category's tools are hidden from `tools/list` and a call is refused.
5. The policy file is under `%ProgramData%\AiDevHelpers\mcp-http\policy\`. The tray changes it through the elevated script runner (UAC each change). The server only reads it.
6. About page also has "copy diagnostics" (versions, service state, instance list).

## Design

- **Categories.** `[ToolCategory("name")]` on a `[McpServerToolType]` class sets its default; the same attribute on a method overrides it, so the large `IdeTools` class can be split (debug, edit, kill, read). Every class and method that registers a tool must resolve to a category; a test fails otherwise, for registered and conditionally registered classes. Dead classes (`PackageTools`, `ProjectTools`, never registered) are skipped. `other` may not hold a `[DangerousTool]`. Names: `ide-read`, `ide-edit`, `ide-debug`, `code-index`, `code-work`, `files`, `git`, `build-test`, `process-exec`, `containers-wsl`, `install-setup` (tool_install, repo_setup, extension), `config`, `models`, `diagnostics`, `localization-lint`, `server-control`, `other`. Unit 1 fixes the exact class-to-category table in this file.
- **Tool names.** `ToolPolicy` builds its name-to-category map from the registered tools' own names (not a regex copy), asserted in a test. An unknown name or null name gets the strictest mode (`request`, or refuse when there is no channel).
- **Policy file.** `policy.json`: `{ "categories": { "<name>": "allow|request|deny" } }`. Only changes are stored; a missing file or an empty `categories` object means defaults. Fail closed: a read that fails or does not parse keeps the last good policy in memory; with no last good policy, every `[DangerousTool]` and code-execution tool is `request`. An unknown category or mode in the file is ignored with a log line, never read as `allow`. The server re-reads on a cheap stat check (length and write time) before each call and on the existing control poll, and sends `notifications/tools/list_changed` to open sessions (model: `ControlSession.BroadcastAsync`).
- **Not deniable.** `server-control` is always `allow`, so a paused server can be resumed (`ServerControlGate.AlwaysAllowed`).
- **Gate.** In the call filter, `ToolPolicy.Decide` runs first, before the toolset `file_edit` shortcut (`McpServiceCollectionExtensions.cs` ~222-249), so that path obeys `deny` and `request`. `Refuse` returns an error result. `Ask` goes to `ApprovalGate`. `Allow` applies the existing scope rule. With no `IApprovalChannel` (stdio), `request` refuses (fail closed); `deny` applies on both transports. The `tools/list` hiding is cosmetic; the call-side refusal is the control, and tests call a hidden tool directly.
- **Writer and ACL.** The elevated script creates or repairs the `policy` folder with an admin-only ACL (Users read only, no inheritance, as `AdminOnlyDirectory.BuildSecurity`), and writes atomically (temp file in the folder, then move). It takes `category=mode` pairs, validates each against the enum and the category list, and rebuilds the file itself; it never copies a user-writable file. The script checks its SHA-256 against `scripts/set-tool-policy.sha256` first (model: `service-repair.ps1`). It is added to `installer/package.elevated.json`, the `build-installer.ps1` file list and `PackageScripts` (with its test). Arguments are not a `*` pattern; the script validates every argument and fails closed.
- **Read-back.** The server reports the loaded policy and any parse error on `/healthz` (or the tray status read), so the tab can show whether Apply took effect.
- **Tray.** A separate `PolicyViewModel` and Policy tab: a row per category with a mode picker, the registered tool count, a warning that `request` on a chatty category prompts on every call (30 s limit, fail closed), and Apply.
- **About page.** Version, build, components (service, tray, shim, VS and VS Code extensions with versions), links (repo, docs, log folder), and "Copy diagnostics". Diagnostics redact the user name and home folder in paths.

## Units

| # | Unit | Done when |
|---|---|---|
| 1 (done) | `ToolCategoryAttribute`, coverage test, then the attribute on every class and method; the attributes in code are the class-to-category table | Coverage test red with the attribute unused, green after; `DocsMatchCodeTests` and `mcp-tools.md` still pass |
| 2 (done) | `ToolPolicy` (read, defaults, decide, last-good, name map), pure | Tests: defaults, each mode, `CodeExecution` asks under `allow`, malformed or unreadable file does not widen, unknown name is strict, `server-control` not deniable |
| 3 (done) | Gate, `tools/list` filter and `list_changed` use `ToolPolicy` | Tests: deny refuses a hidden tool called directly, including the toolset `file_edit` path; request asks inside roots; no channel and request refuses; allow keeps the scope rule; today's `ServerControlTests` and approval tests unchanged |
| 4 (done; elevated write not run) | `set-tool-policy.ps1`, pin, manifest, installer list, `PackageScripts`, ACL writer | Script rejects unknown categories and modes; admin-only folder check (`IsAdminOnly`); pin test; no elevated run in CI |
| 5 (done; not seen on screen) | `/healthz` policy read-back and the tray Policy tab (`PolicyViewModel`) | VM tests: loads, edits, applies through a fake runner, shows the read-back; localized strings |
| 6 (done; not seen on screen) | About page and diagnostics text (independent; do not hold the policy merge on it) | VM tests for the text and redaction; facts read from files, not hard-coded |
| 7 (done) | Lite gate, merge to `wip`, update the plan table | `wip` pushed, plan row 11a updated |

Unit 3 does not merge to `wip` before unit 4, unless the default is a no-op covered by the regression tests above.

## Not verified at the end

A real elevated apply, a new script needing a scripthelper approval after a package update, the tab on screen, and a real client seeing a hidden category.

## Review (Sonnet, 2026-12-05)

All 12 findings applied above: file_edit shortcut bypass, policy folder ACL, fail-open on a bad file, `allow` weaker than today, stdio `request`, no `tools/list` enforcement or `list_changed`, per-class categories, name mapping, dead and conditional classes, installer wiring for the script, unit order and read-back, `server-control` and diagnostics redaction.
