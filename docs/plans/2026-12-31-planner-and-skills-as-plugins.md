# Planner and skills as plugins
State: approved
Change: Unit 5 packaging partly done in 86050dfc: three sample plugins bundled, not five; the Plugins folder is cleared on upgrade. Units 1 to 4 and the rest of unit 5 still pending.
Change: Fold review findings: no raw template copy; build before test; test the staged output; units 3 and 4 merged; docs and live check merged.
Change: Add unit 7 for the tool-name doc drift found by the source check, and correct the plan's note on the sample branch.
Rechecks: plan=1 implementation=0 reset=0

## Units

### Unit 1: Planner plugin project
Status: pending

- [ ] Failing test: the planner plugin, staged from its build output and loaded through PluginHosting.Add, has manifest id aidevhelpers.planner, state loaded, no errors, and zero tools.
- [ ] Create the project with dotnet new aidevplugin -n Planner --idPrefix aidevhelpers --source submodule, with the required author and pluginsVersion. Fix every PluginName and PLUGIN_ token and every ../../external path. Remove the template's greeting tool and tests, and keep README.md and CHANGELOG.md, which are required.
- [ ] Delete or merge the template's Directory.Build.props, Directory.Packages.props, nuget.config, CI and docs that conflict with the repo.
- [ ] Add a ReferenceOutputAssembly=false ProjectReference and a copy target so the plugin builds before its test. Add Common, Core and tests to AiDevHelpers.slnx.
- [ ] Tests green.

### Unit 2: Move the plan tools into the plugin
Status: pending

- [ ] Failing test: plan create, review and approve produce the literal outputs and files recorded in a golden fixture, in a scratch repo on F:\.
- [ ] Move PlanTools.cs, PlanDocument.cs, PlanSchedule, PlanConcurrencyReply, PlanGit, PlanOptions and their strings, plus the CodeWorkOptions and ModelServerOptions they read. Choose which CodeWorkOptions moves: MCP.Core has one and CodeWorkHelper has one. Keep docs/plans in the repo root as storage.
- [ ] Keep the planning category so existing policy still applies, or test the migration of the planning deny policy.
- [ ] A plugin tool call is limited to 2 minutes, which equals the model review timeout. Shorten the review or raise the limit, and test a slow generator.
- [ ] Update tools.snapshot.json, ApprovalTierTests, ToolRegistryTests, CallToolStagesTests and mcp-tools.md in this unit.
- [ ] Tests green; the server no longer registers plan tools.

### Unit 3: make-plan skill from the plugin
Status: pending

- [ ] Failing test: the planner plugin carries skills/make-plan/SKILL.md with frontmatter name make-plan, and its LF-normalised hash equals a pinned value recorded before the move.
- [ ] Failing test: skill_get make-plan returns the text of a fixture SKILL.md with distinct text when the planner plugin is enabled, and refuses with a message saying how to enable it when it is not.
- [ ] Read the verified planner folder's SKILL.md through an injected skill service that replaces the static SkillCatalog. List SKILL.md in the manifest's verified files and test a tampered copy.
- [ ] Enablement: loaded at start and current policy not deny or null. Ask counts as enabled. Disabling refuses at once; enabling needs a restart, and the message says so.
- [ ] Tests: safe mode, untrusted, strict or unprotected policy, plugin absent, SKILL.md missing, disable after start, implement-plan still served, names listing, the server assembly lacks skills/make-plan.md, and the planning hook refusal says how to enable the planner.
- [ ] Update the embedded-skill description, tool snapshot, SkillToolsTests and docs/ide-bridge.md. Tests green.

### Unit 4: branch-cleanup as a plugin skill
Status: pending

- [ ] Failing test: the branch-cleanup plugin (id aidevhelpers.branchcleanup) provides the branch-cleanup text with the same frontmatter and a hash equal to the original, generalised for any repo.
- [ ] Failing test: skill_get branch-cleanup returns it when enabled, refuses when disabled, and returns it when enabled with no policy entry.
- [ ] Keep a stub at .claude/skills/branch-cleanup that calls skill_get branch-cleanup, so Claude Code still loads it here.
- [ ] cleanup_scan and cleanup_plan stay in the server in SourceControlTools.cs; only the skill text moves.
- [ ] PlanToolsTests.RepoRoot looks for a different marker than .claude/skills.
- [ ] Tests green.

### Unit 5: Default enablement and packaging
Status: pending

- [ ] Failing test: a plugin tool with no policy entry is listed in tools/list, and a call with no policy file runs.
- [ ] Fix ToolPolicy.Decide so plugin tools with no entry are allowed when the policy is readable and not strict.
- [ ] Create feat/ship-sample-plugins in the PluginSample submodule with the sample packaging work. The branch exists in the worktree's submodule, with plan commits only. Add Cookbook to pack-sample-plugins.ps1. Partly done: Cookbook is in McpBridge's scripts/pack-sample-plugins.ps1 (86050dfc, merged to wip). No submodule branch was made, and the submodule's feed folder still gets .nupkg files from the pack script.
- [x] build-package extracts each zip to Plugins\<Name>\ and fails if one is missing (86050dfc). Done for Notes 1.1.0, NotesReport 1.0.0 and Cookbook 1.0.0. Open: the test with all five plugins loaded and no policy entry, which waits for units 1 to 4.
- [ ] Installer: use SuppressibleMsgBox with safe defaults so a silent install cannot hang. Open. Clear Program Files\AiDevHelpers\Plugins before an upgrade: done in service-install.ps1 (86050dfc, re-pinned). Open: test an upgrade.
- [ ] Headless check: /VERYSILENT /SUPPRESSMSGBOXES /NORESTART; assert the exit code, the loaded plugins and the listed tools.
- [ ] Remove this machine's aidevhelpers.notes deny entry with an elevated plugins enable step. Tests green.

### Unit 6: Docs, DocsMatchCodeTests and live check
Status: pending

- [ ] Rewrite the stale plan and skill_get rows in docs/ide-bridge.md with plugin ids and the disabled behaviour.
- [ ] Failing test: DocsMatchCodeTests also scans plugin tools and ids, not only MCP.Core, and checks the MCP Name= value rather than the method name.
- [ ] Live check on this machine: install from local wip with the previous installer and policy kept for rollback. Call plan create in a scratch repo on F:\ and skill_get make-plan with the planner enabled, then disable it and confirm the exact replies. Re-enable and recheck.
- [ ] Record the version, the commit and each call's reply in this plan.
- [ ] Run DocsMatchCodeTests and the lite gate.

### Unit 7: Tool-name docs drift
Status: pending

- [ ] Failing test: every server tool's MCP Name= appears in docs/ide-bridge.md or src/Common/src/Resources/mcp-tools.md, with plugin tools included.
- [ ] Add the 50 server tools missing from mcp-tools.md, including plan, skill_get, index_*, timer_*, workload_*, session_* and the 24 ide_* editing and query tools. Use the MCP Name= values.
- [ ] The six ide_ prefixed rows in ide-bridge.md are already fixed (commit ff1d6b82). Add the three names that doc still lacks, if any remain.
- [ ] Tests green; DocsMatchCodeTests passes.
