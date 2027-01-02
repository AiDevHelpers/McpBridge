# Generate-and-confirm flow for code_work and file_edit (depends on 2027-01-01-file-router-and-read)
State: draft
Change: Fold in the review and the person's decisions: a chat handoff returns the prompt; with no IDE connected, a confirmed .cs or .fs edit is refused and the token is kept; the confirm path is bound to the canonical path, action and hash; a create refuses at confirm if the target exists.

## Units

### Unit 1: Contract for generate and confirm
Status: pending

Status: pending

- [ ] Trigger truth table for file_edit: generation runs only for insert, replace and create, only with a non-empty instruction, and only when newText and content are both null. Errors: blank or missing instruction; an unsupported action (delete, rename, rollback); uppercase extension .CS is treated as .cs. Any non-null newText or content edits directly, unchanged.
- [ ] Supported extensions: .cs, .fs and .py, from the router's one registry. Other extensions (.ts, .md) get no generation; tests cover .ts, .md and .CS.
- [ ] Generate request: filePath, action, instruction, root, reason. Generate reply: token, generated content, sha256 of the file read at generation (none for create), the action, and the canonical path.
- [ ] Confirm request: token, confirm true. The token binds to the canonical path, action and sha256; the caller's path is ignored at confirm. Single use, expires after 15 minutes.
- [ ] Per-action replacement: replace covers the oldText region; insert puts the generated text at the anchor; create writes a whole new file. State this in the docs.
- [ ] Create refuses at confirm if the target now exists; test it.
- [ ] Confirm re-runs the root, protected-path and approval checks that a direct edit runs.
- [ ] Chat handoff (decided): a chat handoff returns the prompt for the calling AI to write; the AI's code comes back through confirm with a sha256 baseline and the altered check. An unset model type refuses.
- [ ] One store per tool: the in-memory token store (15 minute expiry) is for file_edit; CodeWorkDraft (CodeWorkStore) stays for code_work with a sha256 field added in unit 3.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: CodeWork on by default
Status: pending

Status: pending

- [ ] The whole code_work family is on by default (decided): SettingKeys.Defaults and SettingsResolverTests change; code_work start, execute and confirm follow the same setting.
- [ ] Assert the default through the configured CodeWorkOptions and the tray's displayed state, not SettingKeys.Defaults alone.
- [ ] Setting is read once at options configuration; a restart is needed after a toggle. Tests build options with the setting off.
- [ ] A stored explicit off stays off after the default changes; test it.
- [ ] When off, code_work start, execute and confirm refuse and say generation needs CodeWork on, where to turn it on, and that a restart is needed. Update CodeWorkDisabled in Strings.resx and the Off by default text in CodeWorkOptions.cs.
- [ ] Default on with an unset model type refuses and writes nothing.
- [ ] Docs updated for the default.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: file_edit generate and confirm
Status: pending

Status: pending

- [ ] Generate: with CodeWork on and a supported extension, the model generates from the instruction; the reply carries the token, generated content and sha256 of the file read at generation (none for create).
- [ ] Confirm writes the content the caller carries; an explicit empty-string check refuses "" and leaves the file untouched; the caller's content is used over draft.Content (fix CodeWorkConfirm).
- [ ] Confirm with content omitted writes the generated text from the token. Test it for file_edit and code_work.
- [ ] Altered detection: compare with the generated content after normalizing line endings for comparison only. A line-ending-only difference gives altered false; a real change gives altered true.
- [ ] Write keeps the file's own line endings, BOM and encoding; test CRLF and BOM files.
- [ ] Stored sha256 is checked at confirm against the disk and the open IDE buffer; a changed file or a dirty buffer is refused.
- [ ] Write path: .cs and .fs go through the IDE; .py is written directly. With no IDE connected, a .cs or .fs confirm is refused and the token is kept (decided). A failed write keeps the token; a retry succeeds and expiry still applies.
- [ ] Hashless old CodeWork draft is refused (decided).
- [ ] Undo: a confirmed write is covered by the rollback action, including deleting a created file; test it.
- [ ] Tests: trigger (null generates; "" and delete and rename and rollback do not); wrong or reused token; token expiry; altered false for line endings only and true for a change; caller content beats draft.Content; hashless draft refused; .py direct write; .cs and .fs through the IDE; no IDE refuses and keeps the token; failed write keeps token and retry succeeds; setting off blocks confirm; changed file refused; dirty buffer refused; create refused when the file now exists; token cannot write another path; concurrent double confirm; generate blocked when off; unset model type and failed reply write nothing; insert and replace with oldText absent or ambiguous; handoff returns the prompt; capped reply not writable; timeout writes nothing.
- [ ] Lite gate green. Commit, push, merge into wip.
