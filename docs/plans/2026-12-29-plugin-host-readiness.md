# Plugin host readiness: what plans B and later need from the host
State: draft

## Units

### Unit 1: Per-tool time limits and progress (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

Depends on plan E (manifest schema version 3). Order: E, this plan, then B. A plugin call stops at 2 minutes (PluginHosting.CallTimeout), 3 timeouts block the plugin, and tools cannot report progress; container exec and wsl run allow 600 s, gates and builds run longer. User decisions 2026-12-29: plugins load only in the Http host; see docs/plans/review-2026-12-29-plugin-plans.md.

- [ ] Failing test: a plugin tool that declares a longer limit runs past the default and completes.
- [ ] A tool attribute and manifest value declare a time limit, capped by a host maximum (default 30 minutes); undeclared tools keep 2 minutes.
- [ ] A call that declared a long limit does not count toward the block when it is cancelled by the client.
- [ ] A plugin tool can report progress and observe cancellation through a plugin-facing interface.
- [ ] Long calls must not fill all 4 slots: a test shows a short tool of the same plugin still runs or is refused with a code.
- [ ] Done: tests for over cap, undeclared, cancel, progress order and result size cap pass; lite gate.

### Unit 2: Process library for plugins (repos: AiDevHelpers.ProcessHelpers, AiDevHelpers.Plugins, McpBridge)
Status: pending

Container and other helpers use AiDevHelpers.Common.Processes, which a plugin cannot reference.

- [ ] Failing test: a fixture plugin built against the package starts a process and loads in the host.
- [ ] Choose the types plugins need (run, output cap, timeout, kill tree) and put them in one package without MCP.Core or app references.
- [ ] Add it to the host-provided assembly list in pack-plugin.ps1 and the loader's shared context.
- [ ] A plugin resx travels with its plugin; no plugin references MCP.Core strings.
- [ ] Done: fixture loads and runs a process, a timeout kills the child tree; lite gate.

### Unit 3: Elevation contract offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

Gate, container and later plugins need the ScriptHelper broker (IElevRunner and ProcessElevRunner). The broker, its pins and approvals stay in the host; the plugin only asks.

- [ ] Failing test: a fixture plugin runs an already approved script through the contract and gets its exit code.
- [ ] List the operations plugins may use (run an approved script, verify) with a danger level each; approve, register and secrets are not exposed.
- [ ] The broker's own approval and SHA-256 pin checks apply unchanged; the approval text names the plugin.
- [ ] Refused for a plugin whose policy is deny, for background (hosted service) calls that need approval, and in safe mode.
- [ ] Done: tests for unpinned script refused, denied plugin refused, broker not running; lite gate.

### Unit 4: Model access offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

wsl do plans actions with ModelServerClient, which stays in the host.

- [ ] Failing test: a fixture plugin gets a completion from a fake model server through the contract.
- [ ] A narrow interface: a prompt in, text out, with a size cap and cancellation; no endpoint, key or HttpClient reaches the plugin.
- [ ] The host picks the backend from its existing settings and returns a coded NotAvailable when there is none.
- [ ] Done: tests for no backend, timeout, oversize prompt; lite gate.

### Unit 5: Per-call audit log (repo: McpBridge)
Status: pending

The server has no per-call audit record; plans G and I assume one.

- [ ] Failing test: one plugin call writes one record naming the plugin, tool, level, policy decision, approval result, outcome and duration.
- [ ] One record for every tool call, core or plugin, including refused calls; arguments are stored only as a hash, never values or secrets.
- [ ] Location %LOCALAPPDATA%\AiDevHelpers\logs\audit, daily files kept 30 days, pruned on day change; a write failure never fails the call and is reported in status.
- [ ] Approval windows and records name the plugin.
- [ ] Done: tests for refused, ticketed, failed and concurrent calls, rotation and no argument values in the file; lite gate.

### Unit 6: Carry category policy over to plugin ids (repo: McpBridge)
Status: pending

A plugin tool is policed by its plugin id, so a category mode would be lost when a helper moves. User decision: copy it over.

- [ ] Failing test: a policy file with containers-wsl set to deny gives both new plugin ids deny on first start.
- [ ] A plugin's manifest names the core category it replaces; on first install the host copies that mode to the plugin id, once, never looser than the category, and never over an existing plugin entry.
- [ ] A fresh install gives the category default.
- [ ] Only release-shipped built-ins may name a replaced category; a user-folder plugin that does is refused.
- [ ] The old category is dropped from ToolPolicy, PolicyWriter and the tray once no tool uses it.
- [ ] Done: tests for deny, request, allow, existing entry kept, second start unchanged; lite gate.

### Unit 7: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)
Status: pending

User decision: one repo with a folder per helper. Creating the public repo is hard to undo: ask the user before creating it, naming the repo and licence.

- [ ] After the yes: create AiDevHelpers.Plugins.BuiltIn (default branch wip), add it as submodule external/Plugins.BuiltIn, add it to the plugin gate.
- [ ] One placeholder built-in plugin with a test.
- [ ] Failing test: the built package holds Plugins\<name>\ with plugin.xml, assemblies and README and passes PluginVerifier.
- [ ] scripts/build-package.ps1 publishes the built-ins from the pinned submodule commit.
- [ ] Done: package build and check pass; lite gate.

### Unit 8: Installer and updater ship built-ins (repo: McpBridge)
Status: pending

An update mirrors the package, so built-ins must come from it, and their folder must be admin-only.

- [ ] Failing test: after a staged update the built-ins match the new package and user plugins and policy are untouched.
- [ ] Install Plugins beside the Http host under Program Files with admin-only write; the loader refuses it when user-writable or a link.
- [ ] Seed policy for built-ins through unit 6, not by omitting files.
- [ ] A removed built-in is deleted by the update; rollback of a failed update restores the previous set.
- [ ] Done: installer tests for fresh install, upgrade, rollback; lite gate.

### Unit 9: Verification on the installed server
Status: pending

- [ ] Install from local wip and load the placeholder built-in.
- [ ] Run a call longer than 2 minutes with progress, an elevation call, a model call and check their audit records.
- [ ] Upgrade over a policy file with a category set to deny and check the plugin stays denied.
- [ ] Restart the service with a session open through the shim.
- [ ] Restore the machine's policy and settings; record results in the plan. Done when all pass or each failure has a unit.
