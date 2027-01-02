# file_edit contract

Behavior ported from AiDevHelpers `PatchEngine` (`AiDevHelpers.CodeHelper/Patching/PatchEngine.cs`) and `CodeHelperTools.EditFile`.
Differences by design: results are JSON (`{ok, error, ...}`), no re-indexing, backup folder `.aidevhelpers/backups`.

## Tool: one step
- `file_edit(editAction, filePath?, root?, ...)` (Low) validates and applies an edit in one call. It returns `{ok, filePath, linesChanged, backupPath, dryRun, description}`, or `{ok: false, error}` with the reason. There is no token and no confirm tool.
- Before any write the edit is checked with a dry run: the old text must be found and the occurrence must be valid. A failed check writes nothing and returns its error.
- `dryRun=true` runs the check only and writes nothing.
- `editAction` is trimmed and case-insensitive: `apply, insert, delete, rename, rollback, create`. Unknown action: refused.
- `create` (`filePath`, `content`) writes a new file. It refuses a path that already exists, and a path outside the workspace root. Its reply has `linesChanged` for the new file and no backup, since nothing was overwritten.
- A `.NET` file (`.cs`, `.csproj`, `.sln`, …) is applied through the open IDE's `replaceInFile` in the same call (see the IDE path section below). The IDE launches only when the apply needs it. It needs one IDE solution open or known for the root; otherwise the call is refused before any write.
- `code_work` confirm, `fix_code` enable-analysis and the plan executor write through the same one-step path in-process (`ExecuteAsync`/`PlanAndConfirmAsync`).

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
3. Read bytes; detect encoding: UTF-8 BOM, UTF-16 LE BOM, UTF-16 BE BOM, else UTF-8 without BOM. Encoding is kept on write. Refused, file left byte-identical: UTF-32 (either BOM order), bytes that are not valid in the encoding, a NUL with no BOM, and a lone CR (not part of a CRLF). The same list applies in the VS bridge, the VS Code bridge and `replaceInFiles`.

### Newlines (apply, insert, literal delete)
- Matching runs on text where each CRLF is one line break. An LF in an edit matches a CRLF in the file, and a CRLF in an edit matches an LF. An edit that starts with an LF does not match the LF of a CRLF pair. A bare CR in an edit matches nothing.
- Matches do not overlap: the search advances by the match length. `aaaa` with `aa`: occurrence 0 is at index 0, occurrence 2 at index 2, occurrence 3 is not found.
- Written text takes the ending of the region it replaces: a one-line match takes its line's terminator; a match on a last line with no terminator takes the file's majority ending; a multi-line match with one ending takes it; a mixed multi-line match takes the majority of the original file. Ties take CRLF; a file with no line breaks takes LF. The majority is counted on the file the batch started with.
- Insert writes only the inserted content and keeps the anchor's bytes. The IDE path sends insert with `insert: "before" | "after"` so the bridge never rewrites the anchor.
- Regex delete matches the normalized text: `\n` and `$` match CRLF lines, and `.` does not take a CR. Bytes outside the match are kept.
- Rename keeps CRLF bytes. Create writes content unchanged.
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
A batch (`EditBatchOperation`) applies its steps in order to one text copy and writes once. A failing step returns the step number and writes nothing. Each step matches the text left by the earlier steps; the line ending majority is taken from the file before the batch. A batch with a rename or regex delete is refused on the IDE path.

## IDE path (.NET files)
- Route: refused unless exactly one solution is open or known for the root. A known solution with no open instance is launched only when the apply needs it, and the apply stops with an error if the launch fails.
- Apply: `replaceInFile` in one call. Open unsaved documents are skipped and reported, and the write is refused for that file. A refused IDE reply with the file unchanged keeps the IDE's error; a changed file reports the outcome as unknown.
- Compile check: after a `.cs` write, the IDE builds and reports error count and the first message. The check only reports; it never refuses the write. A build that does not finish in time reports "did not run".

## Config
`RequireAnchorMatch` (default true). Backup folder name fixed at `.aidevhelpers/backups` in v1.
