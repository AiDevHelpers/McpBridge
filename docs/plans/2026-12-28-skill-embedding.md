# Embed the plan skills and serve them on call
State: approved

## Units

### Unit 1: Embed the skill text in the server
Status: pending

- [ ] Failing test: the make-plan and implement-plan texts are embedded resources of AiDevHelpers.MCP.Core and equal the repo's .claude/skills copies.
- [ ] Copy the two SKILL.md bodies into src/MCP/Core/src/Skills/ as embedded resources (EmbeddedResource in the csproj).
- [ ] Tests green.

### Unit 2: Serve a skill on call with skill_get
Status: pending

- [ ] Failing test: skill_get with name make-plan returns its text; an unknown name returns ok false and lists the known names.
- [ ] Failing test: skill_get does not appear in any reply other than its own call (nothing is sent until called).
- [ ] Implement skill_get in a new tools class registered in McpServiceCollectionExtensions; update the tool snapshot and the hard-coded-strings allowlist if needed.
- [ ] Tests green.

### Unit 3: Stop loading the skill files
Status: pending

- [ ] Failing test: the repo has no .claude/skills/make-plan or implement-plan folder after the change (the embedded copy is the source).
- [ ] Remove .claude/skills/make-plan and .claude/skills/implement-plan from the repo.
- [ ] Point the planning hook text at skill_get with name make-plan instead of the skill name; update plan-intercept tests.
- [ ] Tests green.

### Unit 4: Docs and live check
Status: pending

- [ ] Document skill_get in docs/ide-bridge.md and mcp-tools.md.
- [ ] Live check: call skill_get make-plan through the bridge and confirm the text returns only on that call.
- [x] Record the result in the plan. Live check, 2026-12-28: a harness built from this branch called skill_get with make-plan (returned 2946 characters, starting with the frontmatter name) and with an unknown name (refused, with the known names listed). The bridge session still held its old connection, so the call through the reconnected server is pending a /mcp reconnect.
