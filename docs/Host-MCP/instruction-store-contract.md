# Instruction store contract

Public contract for the editable instruction store and its MCP tools, served by the AiDevHelpers MCP server
(`src/MCP/Core/src/Instructions/`). Migrated from AiDevHelpers (unit 2a).

## Toggle

- `skills.instructionStore` (default on) in the settings store; see `settings-store-contract.md`.
- Read at startup. When it is off, the instruction tools are not registered. A change takes effect on
  restart; the tray shows a restart notice (decided 2026-12-01).

## Store location

- Folder: one subfolder per instruction, each containing `SKILL.md`.
- Default: `%USERPROFILE%\.aidevhelpers\instructions\skills`.
- Override: environment variable `AIDEVHELPERS_INSTRUCTIONS_DIR`.
- A missing folder is not an error; the store is simply empty.

## File format

`SKILL.md` starts with a frontmatter block:

```
---
name: tdd
description: Test first: write and record a failing test before implementing.
---
Body...
```

- `name` must match the folder name and be lowercase letters, digits, and hyphens.
- `description` is one line and is what `list_instructions` shows.
- A folder without `SKILL.md` is ignored.

## MCP tools

| Tool | Arguments | Returns |
|---|---|---|
| `list_instructions` | none | One line per instruction: `- name: description`, sorted by name. |
| `get_instruction` | `name` (string) | The full `SKILL.md` text, frontmatter included. |

- An unknown or invalid name returns a message naming the problem; it never reads outside the store.
- An empty store returns a message that gives the store path and the env var to set.

## Automatic injection

- Injection is on unless `AIDEVHELPERS_INSTRUCTIONS_INJECT=off`. The on-demand tools always work.
- Injection goes into the tool response, not the prompt: the client only sees what a tool returns.

## Not yet implemented

- A settings-store key for the store path (env vars only for now).
- Installer copy from repo defaults to the store folder.
- Stubs replacing the harness skill files (requires approval).
- Tray "restart pending" notice when a `skills.*` toggle changes (decided 2026-12-01).
