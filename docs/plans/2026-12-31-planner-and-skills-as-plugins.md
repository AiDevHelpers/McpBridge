# Planner and skills as plugins
State: draft

## Units

### Unit 1: Plugin project for the planner
Status: pending

- [ ] Failing test: the planner plugin loads from the package Plugins folder and lists its plugin id.
- [ ] Create the plugin from external/Plugins/templates/plugin (id aidevhelpers.planner) in src/Plugins/Planner, and add it to the solution.
- [ ] Tests green; the plugin lists zero tools before the move.

### Unit 2: Move the plan tools into the plugin
Status: pending

- [ ] Failing test: plan create, review and approve work through the plugin and return the same results as the server tools.
- [ ] Move src/MCP/Core/src/PlanTools.cs, PlanDocument.cs and their tests into the plugin. Keep docs/plans in the repo root as the storage.
- [ ] The server no longer registers plan tools; tests green.

### Unit 3: Keep skill_get as the fallback for make-plan
Status: pending

- [ ] Failing test: skill_get make-plan returns the plugin's text when the planner plugin is enabled, and refuses with a clear message when it is not.
- [ ] Change src/MCP/Core/src/SkillTools.cs and SkillCatalog to read from the plugin. The planning hook text stays as it is.
- [ ] Tests and tool snapshot green.

### Unit 4: Move the make-plan skill text into the plugin
Status: pending

- [ ] Failing test: the planner plugin carries skills/make-plan/SKILL.md with frontmatter name make-plan, and its text equals the text skill_get returned before.
- [ ] Move src/MCP/Core/src/Skills/make-plan.md into the plugin and remove the embedded resource.
- [ ] Tests green; the server embeds no skill text.

### Unit 5: Branch-cleanup as a plugin skill
Status: pending

- [ ] Failing test: the branch-cleanup plugin (id aidevhelpers.branchcleanup) provides the branch-cleanup skill and its tools.
- [ ] Create the plugin project and move the skill out of .claude/skills/branch-cleanup, which is then removed.
- [ ] Plugin smoke test green.

### Unit 6: Ship the plugins by default
Status: pending

- [ ] Failing test: the package build copies the planner, branch-cleanup and sample plugins (Notes, NotesReport, Cookbook) into Plugins\<Name>\.
- [ ] Update scripts/build-package.ps1 and installer/AiDevHelpers.iss; include the sample-plugin work from feat/ship-sample-plugins.
- [ ] Package folder lists every plugin; installer build and a headless install check pass.

### Unit 7: Docs and live check
Status: pending

- [ ] Document the plugins in docs/ide-bridge.md and src/Common/src/Resources/mcp-tools.md.
- [ ] Live check: install from the package, enable the planner, call plan create and skill_get make-plan through the bridge; disable it and confirm both refuse.
- [ ] Record the result in this plan.
