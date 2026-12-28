# Plan helper: context stages and loop reset
State: approved

## Units

### Unit 1: Loop reset on the recheck limit
Status: pending

- [ ] Failing test: recheck at the limit returns ask true and allowed false, and changes no count (existing behaviour, kept).
- [ ] Failing test: recheck with resetLoop true at the limit zeroes the pass count for that stage, records a Rechecks reset line, and returns allowed true.
- [ ] Failing test: resetLoop is refused when no problem-area context was recorded since the last reset (see unit 2).
- [ ] Implement resetLoop on the recheck action in PlanDocument.Recheck and PlanTools (new parameter, schema updated).
- [ ] Tests green.

### Unit 2: Context stages before the loop and between loop sets
Status: pending

- [ ] Failing test: a context action with stage goal writes docs/plans/context-<name>.md and commits it; review refuses until a goal context exists.
- [ ] Failing test: a context action with stage problem appends a dated entry naming the flagged areas; resetLoop (unit 1) is refused until one exists since the last reset.
- [ ] Failing test: review includes the latest goal context and the latest problem context in its handoff prompt.
- [ ] Implement the context action in PlanTools and PlanDocument, and the file commit through the existing commit path.
- [ ] Tests green.

### Unit 3: Docs, skills and tool snapshot
Status: pending

- [ ] Update docs/features.md and docs/ide-bridge.md for context and resetLoop.
- [ ] Update the make-plan and implement-plan skill text for the context stage and the ask-at-limit rule.
- [ ] Update src/Common/src/Resources/mcp-tools.md; regenerate tools.snapshot.json; DocsMatchCodeTests green.
- [ ] Tests green.

### Unit 4: Live check through the bridge
Status: pending

- [ ] In a scratch repo, run create, context goal, review, recheck to the limit, then recheck resetLoop after a problem context.
- [ ] Record the result in the plan.
