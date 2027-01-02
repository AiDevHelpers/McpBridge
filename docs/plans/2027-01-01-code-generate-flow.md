# Generate-and-confirm flow for code_work and file_edit (depends on 2027-01-01-file-router-and-read)
State: draft

## Units

### Unit 1: Contract for generate and confirm
Status: pending
Review: model=sonnet prompt=dc44a7d79d8b
[high] Generate and confirm request and reply fields, and the per-action replace/insert/create table, are not stated -- write them in the plan. [high] Confirm has no safety binding and writes without a prompt -- bind the token to canonical path, action and hash; ignore caller path; single use; re-run root, protected-path and approval checks. [medium] Create stores no sha256, so a file appearing before confirm can be overwritten -- refuse at confirm if target exists. [medium] Trigger truth table missing (replace with no code, newText with instruction, one of newText/content null) -- define errors and direct edits. [medium] Chat handoff is both decided-at-approval and open, and has no token, hash or altered baseline -- decide before approval and define how AI-written code returns. [medium] CodeWorkDraft sha256 field has no task to add, set or check -- add one with changed-file refusal tests. [low] Missing tests: blank instruction, uppercase .CS, each unsupported action; .ts/.md tests are not in Unit 3 -- add them. [low] No gate or commit step -- add one or merge into Unit 3. QUESTION: For a chat handoff, should file_edit return the prompt or refuse?

- [ ] Generation runs only for the named actions (insert, replace with no code, create), and only when newText and content are both null (not empty, and not for delete, rename or rollback). A non-empty instruction field is required; it is new, since file_edit has none today.
- [ ] Supported extensions: .cs, .fs and .py, registered in the router's helpers (the list lives in one registry). Other extensions (for example .ts and .md) get no generation; tests cover .ts and .md.
- [ ] Define the generate request and reply, and the confirm request and reply, for file_edit. Define what is generated and replaced: the whole file, or the oldText region (state which per action). A create with no existing file stores no sha256 and says so.
- [ ] One store per tool, decided now. The in-memory token store (15 minute expiry) is for file_edit only. CodeWorkDraft (persisted by CodeWorkStore) stays for code_work; its sha256 field is added there. Tokens and drafts do not share one store.
- [ ] Draft model outcomes: a chat handoff (ModelRouter.ChatTarget) returns the prompt for the calling AI to write (decided by the person when this plan is approved, open); an unset model type refuses; a failed, capped or timed-out reply writes nothing, and a capped reply is never writable.
- [ ] Generated edits are written on the AI's confirm call without a person prompt. This is the intended behaviour, stated in the docs.
- [ ] Open for the person before coding: for a chat handoff, return the prompt or refuse?

### Unit 2: CodeWork on by default
Status: pending
Review: model=sonnet prompt=944dcae87c2d
[medium] Setting is read once, so off-blocks-confirm only holds after restart; build the test from options configured with off and say so. [medium] A default-on test on SettingKeys.Defaults alone would pass if CodeWorkOptions or the tray still showed off -- assert through configured options and the tray's displayed state. [medium] Missing test: an explicit stored off stays off after the default changes. [medium] Missing tests: code_work start and execute refused when off; default on with unset model type refuses and writes nothing. [low] Off-blocks-generation covers file_edit, which does not exist until Unit 3 -- scope Unit 2 to code_work and move file_edit tests to Unit 3.

- [ ] The whole code_work family is on by default (decided): SettingKeys.Defaults and SettingsResolverTests (line 57) change; code_work start, execute and confirm follow the same setting.
- [ ] When off, the reply says generation needs CodeWork on and where to turn it on (the global tray toggle, read once when options are configured). State that a restart is needed, and update CodeWorkDisabled in Strings.resx and the Off by default text in CodeWorkOptions.cs.
- [ ] Docs updated for the default.
- [ ] Tests: the default is on; off blocks generation and confirm of an existing draft; the off reply text.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: file_edit generate and confirm
Status: pending
Review: model=sonnet prompt=f5e979ada8a7
[high] "An empty returned string is refused by a null check" is wrong: a null check does not refuse "" -- require an explicit empty check, use caller content over draft.Content, test that "" is refused with the file untouched. [high] Disk sha256 misses unsaved edits in an open IDE buffer, which a .cs/.fs IDE write could overwrite -- check buffer or dirty state and refuse; test it. [medium] Behaviour when confirm omits content is unstated -- specify for file_edit and code_work and test it. [medium] No behaviour for .cs/.fs when no IDE is connected -- say refuse (keeping token) or direct write; test it. [medium] Hashless old draft: refuse or ask is undecided, and asking conflicts with no-prompt confirm -- pick refuse. [medium] No undo stated for unprompted write -- say rollback covers confirmed writes including deleting a created file; test it. [medium] Line endings normalized for comparison only -- say which EOL, BOM and encoding get written; test CRLF and BOM files keep them. [medium] Missing tests: confirm on create when file now exists; generate blocked when off; unset model type and failed reply write nothing; .cs through IDE; non-null newText still edits directly; replace with oldText absent or ambiguous; insert; token cannot write another path; concurrent double confirm. [low] Failed-write-keeps-token test would pass if retry were rejected -- assert retry succeeds and expiry still applies. QUESTION: If no IDE is connected, may a confirmed .cs/.fs edit be written directly to disk?

- [ ] Generate: with CodeWork on and a supported extension, the model generates from the instruction; the reply carries the token, the generated content and the sha256 of the file read at generation (or none for create).
- [ ] Confirm: the confirm call writes the content it carries; no further confirm. An empty returned string is refused by a null check, so "" never falls back to the draft. Fix CodeWorkConfirm (draft.Content ?? content drops the caller's edits).
- [ ] Altered detection: compare the returned content with the generated content after normalizing line endings. A line-ending-only difference gives altered false; a real change gives altered true.
- [ ] Stored sha256 is checked at confirm; a changed file is refused.
- [ ] Write path per type: .cs and .fs through the IDE, .py direct; named in the reply. A failed write keeps the token and draft.
- [ ] Tests: the trigger (null generates, "" and delete and rename and rollback do not); wrong or reused token; token expiry; altered false for line endings only, true for a change; caller content beats draft.Content on disk for code_work; hashless old draft refused or asked about; .py direct write; .fs through the IDE; a failed write keeps token and draft; a setting turned off blocks confirm; changed file refused; handoff returns the prompt or refuses, as decided; capped reply not writable; timeout writes nothing.
- [ ] Lite gate green. Commit, push, merge into wip.
