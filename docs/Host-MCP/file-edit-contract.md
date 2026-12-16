# file_edit contract

Behavior ported from TokenSaver `PatchEngine` (`TokenSaver.CodeHelper/Patching/PatchEngine.cs`) and `CodeHelperTools.EditFile`.
Differences by design: results are JSON (`{ok, error, ...}`), no re-indexing, backup folder `.aidevhelpers/backups`.

## Tools: plan, then confirm
- `file_edit(editAction, filePath?, root?, ...)` (Low) plans an edit. It writes nothing and returns `{ok, planned: true, token, summary}`. A refused plan returns `ok=false` with the reason.
- `file_edit_confirm(token, root?)` (Low, inside the approval roots) applies the token. A token is single use and expires. It is refused when unknown, used, or expired, when the file changed since the plan, or when it is presented under another root.
- `editAction` is trimmed and case-insensitive: `apply, insert, delete, rename, rollback`. Unknown action: refused at plan.
- A `.NET` file (`.cs`, `.csproj`, `.sln`, …) is applied in the open IDE on confirm, through the bridge's `replaceInFile` (see the plan-path section below). It needs one IDE solution open or known for the root; otherwise the plan is refused.
- `code_work` confirm, `fix_code` enable-analysis and the plan executor write through the same planner in-process (`PlanAndConfirmAsync`); they write nothing that the planner did not plan.

| action | parameters (required first) | behavior |
|---|---|---|
| apply | filePath, oldText, newText, occurrence=0 | Replace `oldText` with `newText`. 0 replaces all; N replaces the Nth match (ordinal, case-sensitive). Empty `oldText`: "OldText must not be empty." Missing match: "Anchor not found in <file>: '<first 60 chars>…'". Nth missing: "Occurrence N of anchor not found in <file>." |
| insert | filePath, anchor, content, position=after | Insert `content` before or after the first `anchor`. Empty anchor: "Anchor must not be empty." Anchor missing: error, unless `RequireAnchorMatch` is off, then append at end. |
| delete | filePath, pattern, isRegex=false | Remove literal text or regex matches. Regex uses `Multiline`; bad regex: "Invalid regex: <msg>". Literal not found: "Pattern not found in <file>: '…'". |
| rename | filePath, oldName, newName, wholeWordOnly=true, replaceInComments=false | Replace identifier. Whole word uses `\b…\b`. Without `replaceInComments`, lines whose first non-blank text starts with `//`, `/*` or `*` are skipped. No matches: "'<old>' not found in <file>." |
| rollback | backupPath, targetFilePath | Copy a backup over the target. Source must be inside the backup root; target inside the workspace root. Returns `ok=false` otherwise. |

Missing parameter text: "<name> is required for action '<action>'." Applies to filePath, oldText, newText, anchor, content, pattern, oldName, newName, backupPath, targetFilePath.

## Write path (all mutating actions)
1. Resolve the path with the workspace guard (see below).
2. File must exist: "File not found: <path>".
3. Read bytes; detect encoding: UTF-8 BOM, UTF-16 LE BOM, UTF-16 BE BOM, else UTF-8 without BOM. Encoding is kept on write.
4. Apply the operation in memory. Error: no write.
5. `dryRun=true`: return `ok=true`, `dryRun=true`, `linesChanged`; write nothing and create no backup.
6. Backup: byte-exact copy to `<root>/.aidevhelpers/backups/<yyyyMMdd_HHmmss_fff>_<6 hex>_<path with / \ : replaced by _>`. Created with `CreateNew`. Failure: "Backup failed: <msg>", file untouched.
7. Atomic write: temp file `<file>.<guid>.tmp` in the same folder, then `File.Replace`, retried up to 5 times with 25 ms steps on `IOException`. Temp file is always removed.
8. Result: `ok`, `filePath`, `linesChanged`, `backupPath`, `description`.

`linesChanged`: apply = lines in `oldText`; insert = lines in `content`; literal delete = lines in `pattern`; regex delete = line-count difference; rename = match count. Lines = count of `\n` + 1.

## Workspace guard (port of `WorkspacePathGuard`)
- Path is absolute, or relative to the root. Empty: "A path is required."
- No root: "No workspace root is known for this session. Pass 'root'." No cwd fallback. Root comes from `root`, else the repo root found from the current folder.
- Symlinks and junctions are followed; the real location must be inside the real root. Otherwise: "Path '<p>' is outside the workspace root '<root>'."
- Rollback source must resolve under the backup root; the target under the workspace root.

## Batch
A batch (`EditBatchOperation`) applies its steps in order to one text copy and writes once. A failing step returns the step number and writes nothing. Batch plans are one plan kind, `batch`, with its steps in the plan. A batch with a rename, rollback or regex delete is refused on the IDE path.

## IDE path (.NET files)
- Plan: refused unless exactly one solution is open or known for the root (a route with no open instance but one known solution is planned, and launched only at confirm).
- Confirm: `replaceInFile` with `confirm=true`, one call per plan. Open unsaved documents are skipped and reported, and the write is refused for that file.
- Compile check: after a `.cs` write, the IDE builds and reports error count and the first message. The check only reports; it never refuses the write. A build that does not finish in time reports "did not run".

## Config
`RequireAnchorMatch` (default true). Backup folder name fixed at `.aidevhelpers/backups` in v1.
