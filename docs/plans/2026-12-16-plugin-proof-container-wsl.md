# Plugin system 3 of 9 (B): migrate Container and WSL helpers as the proof
State: approved
Change: Each migrated helper becomes its own repo AiDevHelpers.Plugins.<Name> and a submodule of McpBridge
Change: Plan E (shared services) now comes first; migrated helpers use config sections and plugin logging
Change: Whole-plan review: depends on plans A and E, ships as built-ins, uses the CLI and plugin test host
Change: Decisions (user, 2026-12-30): one repo per helper; Container and WSL are not served on stdio servers (Http host only)
Concurrency: 6b201bd4f1c5

## Units

### Unit 1: Unit 1: Re-check the contract against the 0a/0b findings
Status: pending
Review: model=sonnet prompt=40be23ff915a
[high] Plan is stale: the 2026-12-29 decisions (docs/plans/review-2026-12-29-plugin-plans.md) and the plugin-host-readiness plan (docs/plans/2026-12-29-plugin-host-readiness.md) are not folded in -- add readiness as a prerequisite and stop unless its units 1, 3, 5, 8, 9, 10, 11 and 12 are done. [high] The BuiltIn-folder rule with old code kept one release contradicts units 3 and 4 and the 2026-12-29 decision (one BuiltIn repo, folder per helper, core deleted at once) -- replace the rule paragraph. [high] The "Container throwaway gaps" referenced do not exist; plugins-spike-findings.md defers check 5 to this unit -- make unit 1 build that probe and list its gaps. [medium] docs/design.md has no Container or WSL content, and gap and stop handling has no test -- name the sources, list each gap with a failing test, check the PublicAPI diff for removals. [medium] "New package released" predates readiness unit 9 -- defer to that unit.
Depends: none

Rules from plan A unit 0b: the Container and WSL plugins are folders in AiDevHelpers.Plugins.BuiltIn (item 17) and the old core code stays behind its policy item for one release before it is deleted (item 16). Depends on plan A (docs/plans/2026-12-16-plugin-system.md) and plan E (docs/plans/2026-12-16-plugin-shared-services-and-devx.md). Re-read the Plugins repo docs/design.md and the Container throwaway gaps; fix contract gaps in AiDevHelpers.Plugins Abstractions before migrating (failing test first, new package released). Stop and ask if a gap needs a breaking change.

### Unit 2: Unit 2: Open questions to the user: upgrade behavior and old settings
Status: pending
Review: model=sonnet prompt=243db6bc1a3d
[high] The seeding question is already decided by readiness unit 10 (a moved helper keeps the category's mode, never looser, never over an existing entry) -- remove it. [high] skills.wslTools also registers SkillTools (McpServiceCollectionExtensions.cs:491-494), which the plan never mentions -- decide what gates skill_get after the change, with a test that it stays registered. [high] Mapping the toggle into plugin config likely cannot hide the tool, since registered tools must match the manifest -- offer "map false to a policy deny" or "drop", with a test that a user with false gets no WSL on upgrade. [medium] The toggle is also used by SettingKeys, CoreSettings, SettingsTabModel and the resolver tests -- list their removal or retention. QUESTION: Should skills.wslTools=false become a policy deny for the WSL plugin, or be dropped? QUESTION: Which setting, if any, should gate SkillTools afterwards?
Depends: none

Existing installs have container and WSL tools in core with the containers-wsl category policy and a skills.wslTools toggle in the settings files. Seeding the plugin policy item so behavior is preserved on upgrade, and mapping the old toggle into the plugin's config section, is backwards-compat code, so ask first (AskUserQuestion), one question each: seed the plugin policy item or require explicit enable; map the old toggle or drop it. Do not write the compat code before the answers.

### Unit 3: Unit 3: Container plugin repo (AiDevHelpers.Plugins.Container)
Status: pending
Review: model=sonnet prompt=78773c484d74
[high] Own repo and submodule contradict the one-BuiltIn-repo decision -- make it a folder in external/Plugins.BuiltIn (readiness unit 11). [high] Plugins load only in the Http host, so removing ContainerTools from MCP.Core drops container from stdio servers -- decide and test the chosen behaviour. [high] exec allows 600 s but plugin calls stop at 120 s -- require readiness unit 3, declare the limit, test an exec over 2 minutes. [high] ContainerService uses AiDevHelpers.Common and MCP.Core Strings, unavailable to a plugin -- depend on readiness unit 5, move the resx, test a non-English error string. [medium] plugin.json, category containers-wsl and a config section are wrong: plugins use plugin.xml and a tool's category equals its plugin id -- rewrite. [medium] No test for level, the required reason parameter or log output near the 200k cap; ContainerToolsTests are not named for the move; SelfTestTools, SelfTestCoverageTests, AiDevHelpers.slnx, ci.yml and MCP.Core.csproj reference the helper -- list each edit. [medium] container is hardcoded in ToolsetRouting.StandaloneOnlyTools -- test that IDE toolsets still refuse the plugin tool. [medium] Packaging (readiness units 11-12) is assumed, and "do not merge to dev or main" does not protect wip -- do not delete core code until those units are done and an installed-package test passes. [medium] No test that a plugin failing to load is reported -- add it. QUESTION: Is losing container and wsl on stdio servers acceptable?
Depends: 1, 2

Create AiDevHelpers/AiDevHelpers.Plugins.Container with scripts/new-plugin-repo.ps1 (public, default wip, abstractions as a submodule of AiDevHelpers.Plugins, reusable CI). Move ContainerTools, ContainerService and their tests out of McpBridge into it (keep history only if the user asks), with plugin.json (declared tools, category containers-wsl, capabilities, config section if the helper has settings), ILogger logging, tool names and behavior identical; tests use the plugin test host. In McpBridge: add submodule external/Plugins.Container, remove the tool class and registration from MCP.Core and the Helpers/ContainerHelper project, ship the plugin in the built-in folder (plan A unit 6) so a fresh install keeps the tools. Policy follows the unit 2 answer. Do not merge this to dev or main before the built-in folder ships in the installer. Submodule branch rules apply. TDD: existing ContainerServiceTests pass unchanged in the new repo; a test that the declared tools match what the plugin registers.

### Unit 4: Unit 4: WSL plugin repo (AiDevHelpers.Plugins.Wsl)
Status: pending
Review: model=sonnet prompt=0f04502545a1
[high] wsl do calls ModelServerClient through WslActionPlanner, and a plugin has no model access -- require readiness unit 8 and test do, no-model, and the secret-in-prompt refusal. [high] wsl run and do package installs allow 600 s and can be cut at 120 s -- require readiness unit 3 and test a long run. [high] Repo AiDevHelpers.Plugins.Wsl contradicts the BuiltIn decision -- use a folder in that repo. [medium] The 0b inventory reference and "keep an interface in core" are stale; only WslTools and WslActionPlanner use WslHelper -- drop the sentence. [medium] "Same as unit 3" names no tests; WslToolsTests, WslActionPlannerTests and WslServiceTests must move -- add tests that do with a state-changing plan and no confirm executes nothing, and a bad package name is refused. QUESTION: If the model contract is not available, should do wait, stay in core, or be removed?
Depends: 1, 2, 3

Same as unit 3 for WslTools, WslActionPlanner and WslHelper, repo AiDevHelpers/AiDevHelpers.Plugins.Wsl, submodule external/Plugins.Wsl, also built-in. The skills.wslTools toggle becomes a key in the plugin's config section per the unit 2 answer. Check what core still needs from WSL code (the 0b inventory) and keep that as an interface in core if needed.

### Unit 5: Unit 5: Verification and lessons
Status: pending
Review: model=sonnet prompt=639901fc9544
[high] Categories identical to the golden snapshot cannot pass, since plugin categories are plugin ids and the snapshot covers core tools only -- list allowed differences and add a snapshot test that loads both built-ins. [medium] No upgrade check: install over an existing policy.json with containers-wsl deny and request, and assert both plugins keep that mode and a removed entry is not re-seeded. [medium] Missing checks: a call over 2 minutes through the shim with cancel, stdio behaviour, IDE-toolset refusal and wsl do. [medium] Deny and re-enable and fresh-install checks change the installed machine with no backup or restore step -- back up policy.json and store.json, list the UAC and tray steps for the person, restore after. [low] "Settings survive deny and re-enable" has nothing to check if neither plugin has settings -- name the setting or drop it. Submodule branches must be named and pushed first.
Depends: 3, 4

Verify both plugins in real VS and VS Code bridge instances through the bridge tools and the plugins CLI; diff the tool list against the golden tools snapshot from plan A unit 0c (names, descriptions, categories, danger levels, toolsets and schemas identical); check each plugin's log and that its settings survive deny and re-enable; confirm a fresh install of the built installer still has the tools. Record contract changes and lessons for the later plans. Lite gate per unit, full gate before any PR; each repo merges into its own local wip. When done, plan F can start.
