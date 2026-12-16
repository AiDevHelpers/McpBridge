# Toolset path contract

A session runs on one toolset path: `VisualStudio`, `VsCode` or `Standalone`. The caller always calls the same tool. The MCP server routes the call to the path the session has locked.

## Choosing the path

Resolution order for a repo:

1. `preferredIde` in the repo's `.claude/aidevhelpers.json` (values `VisualStudio` or `VsCode`). When set, it wins over `toolsetPath`.
2. `toolsetPath` in the repo's `.aidevhelpers/settings.json`. Accepted only when it is one of the three paths and is allowed by the server (see below). Otherwise a warning is returned and the server default is used.
3. The server default: `IdeTools:ToolsetPath` in appsettings, or `IdeTools__ToolsetPath` in the environment. A change needs a restart.
4. `Standalone`, when nothing else is set.

## Server ceiling

`IdeTools:AllowedToolsetPaths` lists the paths a repo may choose. When it is empty, a repo may choose only `VisualStudio` or `VsCode`. A repo cannot enable `Standalone` unless the server lists it, because `Standalone` enables `wsl run` and `container`, which run commands.

## Locking

- A session locks to the repo of its first call that finds one. Discovery uses the call's `root` or `solutionPath`, or the server's current folder.
- A call that names a different repo (`root` or `solutionPath`) re-locks the session to that repo and resolves its path again.
- A call that only falls back to the current folder keeps the lock it has.
- Sessions are keyed by their MCP session id. A stdio host with no session id shares one process key.

## Standalone-only tools

`container` and `wsl` run only on `Standalone`. On `VisualStudio` or `VsCode` they refuse, and the refusal names the path.

`model_server_status` and `model_server_capacity` run on every path.

## File edits on IDE paths

On `VisualStudio` and `VsCode`, `file_edit` plans the edit and `file_edit_confirm` applies it. A `.NET` file goes to the open IDE's `replaceInFile` on confirm; rename, rollback and regex delete are refused for `.NET` files there. The toolset's locked repo no longer sets the edit root: `file_edit` uses the `root` argument, else the repo of the current folder, and the approval gate prompts for a root outside the approval roots.

## Config reading

`RepoSettings.Resolve` reads the repo file when the lock is taken. A repo file change takes effect at the next lock (a new session, or a call that names a different repo).

See also: [file-edit-contract.md](file-edit-contract.md), [model-server-contract.md](model-server-contract.md), and `docs/plans/2026-11-28-toolset-path.md`.
