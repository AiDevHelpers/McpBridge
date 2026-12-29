---
name: gate-rules
description: Run the lite gate before each commit and the full gate before a PR to dev or main; the gate build refuses while the MCP Http process runs.
---
# Gate rules

- Lite gate before each commit; full gate before a PR to `dev` or `main`. Full-gate steps are in `.claude/reference/full-gate.md`, lite steps in the `lite` block of `.claude/reference/lite-gate.md` (`gate_plan`/`gate_run` `mode=lite`).
- The gate build refuses while `AiDevHelpers.MCP.Http` runs, and the gate never stops it. `AiDevHelpers.Host` respawns it after it is closed. Stop the Host only with the person's yes.
- The Tpm step is elevated: it needs the person at the machine for UAC.
- Report each failing step with its output. Do not mark a step passed on a partial run.
