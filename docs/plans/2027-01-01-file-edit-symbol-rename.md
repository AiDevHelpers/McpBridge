# file_edit renames .NET symbols through Roslyn
State: draft
Change: findSymbol replaces the listCodeElements lookup so locals and parameters are covered; units 1 and 2 become one red-then-green commit; the plan, generate, confirm, write pipeline and the reviewer findings are folded in.
Change: Add file_read as unit 1: a read-only tool returning a well-formed JSON payload (path, encoding, line endings, sha256, numbered lines, optional range) that the calling AI uses to build file_edit and rename calls. The later units renumber.
Change: Add a body-edit unit: replace text inside one method, scoped by findSymbol's start and end lines and guarded by file_read's sha256. findSymbol now also returns the end line of each declaration. Later units renumber.
Change: Honor the repo's preferred IDE (.claude/aidevhelpers.json) and support VS Code as well as Visual Studio: findSymbol and the rename and method-edit routes go to whichever IDE is picked, and the VS Code bridge gets findSymbol too. The VS-only refusals are removed.
Change: Fold in the Sonnet review and the answers: launch VS Code when it is preferred and not open; save all changed files after a confirmed rename; the generate-and-confirm flow is one shared flow for code_work and file_edit, split into its own unit. Units 2 and 3 merge, the submodule gets its own branch and push steps, the bridges get line-range replace, and the plan-hash and recovery rules are added. Undo is verified per IDE, not assumed.
Concurrency: e2012191d7f3

## Units

### Unit 1: file_read tool with a well-formed payload
Status: pending
Depends: none

- [ ] Add FileReadTools (read-only) with path, root, optional startLine and endLine. Register it in McpServiceCollectionExtensions (.WithTools), add [ToolCategory], [SafeTool], a reason, and the BuiltInAllow decision. Add the docs/ide-bridge.md entry and the row in src/Common/src/Resources/mcp-tools.md.
- [ ] Reply JSON: path (full), encoding, bytes, sha256 of the file bytes, lineEndings (LF, CRLF, mixed or none), lineCount (a trailing newline does not add a line; an empty file is 0), range {startLine, endLine}, lines [{n, text}]. Text is returned without line endings.
- [ ] Set the size cap from the reply size the client allows (about 60000 tokens). Apply it to the returned range, so a range of a large file works.
- [ ] Binary check reuses the engine's BOM detection, so UTF-16 is not refused. Refuse a path outside root (including a symlink or junction that points outside), a missing file, a real binary, and a file over the cap. startLine below 1, past the end, endLine below startLine or past the end, and a single bound each get a clear message.
- [ ] Make single replace, insert and delete normalize newlines to the file's own line endings, in the text path and both bridges (FileEditEngine.Newlines is used only for batches today).
- [ ] Tests: registration lists file_read; payload shape; sha256 matches disk; CRLF, mixed and none; empty file; no trailing newline; UTF-8 BOM; UTF-16 LE and BE; real binary refused; range bounds; size just under and just over the cap; a file_read to file_edit round trip on a CRLF file with a multi-line oldText.
- [ ] Lite gate green. Commit, push the branch, merge into local wip.

### Unit 2: Lookup contract and tests that parse real source
Status: pending
Depends: none

- [ ] Define the findSymbol result: name (must equal the requested name), kind, containing type, line and column of the identifier, startLine and endLine of the declaration. State whether XML doc comments and attributes fall inside the range (they do, from the first attribute to the closing brace).
- [ ] Add a throwing stub and the IIdeEditApplier method with a refusing default, so the tests fail on assertions, not compile errors.
- [ ] Lookup cases are tested against real source, through the shared Roslyn engine (external/IdeHelpers and RoslynHelper, net10 and net48). Core tests cover parsing of the reply and failure paths only, since a faked bridge only echoes canned replies.
- [ ] Cases: plain declaration; attributed declaration with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo (ordinal); class with one and two constructors (resolves to the type); overloads; property; event; field; enum member; record positional parameter; local function; lambda; out var; pattern; foreach; catch; query variable; generic type; partial class and partial method; @-escaped identifier; a file linked into or multi-targeted by two projects (one match, not two); unsaved file.
- [ ] Bridge failure tests: ok false, no reply, timeout, file not in solution, malformed candidates. Each passes the bridge error through, never reports no match. Assert the recorded call: action, full path, solutionPath, ide.
- [ ] Outside-root file refused before any bridge call.
- [ ] Merged with unit 3 as one commit: red (tests fail on assertions) then green, lite gate green.

### Unit 3: findSymbol in both IDEs (shared RoslynHelper)
Status: pending
Depends: 1, 2

- [ ] Check and record: ideActions.ts already has renameSymbolAt and listCodeElements, and VS Code's renameSymbol routes to RoslynHelper (RoslynRouting.Actions, IdeInstanceRouter.CallAsync).
- [ ] Implement findSymbol in the shared RoslynHelper (net10 and net48). Add it to RoslynRouting.Actions and ROSLYN_ACTIONS. Group candidates by symbol, not declaration, so partial types and partial methods are one symbol; merge constructors into their type across files.
- [ ] Optional selector (line or containing member) on findSymbol, rename and method edit, so same-named locals and overloads can be chosen. Without one, several candidates are refused with kind and line of each.
- [ ] Dirty check: the extension or router refuses when any file is unsaved, since the helper cannot see unsaved buffers.
- [ ] Submodule: create the same-named branch in external/IdeHelpers, commit, push the submodule first, merge it into its wip, then update the superproject pointer.
- [ ] Tests: TypeScript and helper tests for findSymbol and the dirty refusal; conformance/fixtures.json, protocol.md and VsParityTests updated.
- [ ] Dry run with no IDE open refuses with a message to open the IDE, and does not launch one. Say so in the docs and test that no launch happens.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 4: Route .NET rename through the preferred IDE
Status: pending
Depends: 1, 2, 3

- [ ] Precedence: explicit instancePid or ide first, then repo preferredIde in .claude/aidevhelpers.json, then the only open IDE. Ambiguous with no preference is refused. Change the hard-coded VisualStudio in IdeEditApplier and the VS-only LaunchAsync so VS Code is launched when it is preferred and not open (decided).
- [ ] Add confirm, ide and instancePid to file_edit's tool, FileEditRequest and EditResult. A first call without confirm returns planned true, the symbol, the files, and writes nothing. A call with confirm true applies.
- [ ] Branch .cs rename before the engine dry run in FileEditPlanner.ApplyAsync, so dryRun reaches findSymbol and renameSymbol and returns the IDE's file list.
- [ ] Allow RenameOperation in IdeRouted for .cs only. Other .NET extensions stay refused, with no text fallback. Batch rename, wholeWordOnly false and replaceInComments true are refused before any launch. The toolset path keeps refusing rename, with a test.
- [ ] Dirty check across every planned file, not only the declaration file. After apply, verify on disk that every listed file changed. Save all changed files after a confirmed rename (decided).
- [ ] Recovery: back up every planned file before confirm. Refuse the whole rename when any planned file resolves outside root. Carry a plan hash into confirm and refuse on mismatch.
- [ ] newName: validate the identifier, refuse keywords, existing names and names that break compile. Test invalid, keyword, colliding and same-as-old names.
- [ ] Failure reporting: hash every planned file; on a partial failure report outcome unknown with the changed list.
- [ ] Tests: dryRun calls the applier and returns the file list; dryRun false without confirm writes nothing and sends no confirm; confirm sends exactly one confirm true; .vb, .fs, .xaml and the rest are refused with no bridge call; oldName not found; both IDEs open with preference unset, and preference not running; VS Code launched when preferred and not open; the old Rename_on_a_dotnet_file test replaced.
- [ ] Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.

### Unit 5: Generate-and-confirm flow shared by code_work and file_edit
Status: pending
Depends: 1, 2, 3, 4

- [ ] One shared flow, used by both code_work and file_edit: a local model generates the edit code; the generated code goes back to the calling AI for confirm.
- [ ] The calling AI may change the code. Altered code is written without a second confirm. Detect alteration by comparing the returned code with what was generated.
- [ ] Tests: unchanged code writes after one confirm; altered code writes without a second confirm; code_work and file_edit both use the shared flow.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 6: Method-scoped edit with line-range bridge replace
Status: pending
Depends: 1, 2, 3, 4, 5

- [ ] file_edit mode: method name, sha256 (required; missing is refused), optional selector (line or containing member). Occurrence is not allowed in this mode: zero or several matches are refused with the match lines listed. Accepted kinds: method, constructor, property, operator, local function. Fields and types of the same name are refused.
- [ ] Add startLine and endLine to replaceInFile in the VS and VS Code bridges (external/IdeHelpers, fileEdit.ts, protocol and fixtures). Each bridge refuses an unknown range argument rather than editing the whole file. ToolsetFileEditMapper refuses or passes it, with a test.
- [ ] Scope by character span from Roslyn, not by lines, so neighbours on the same line are not matched.
- [ ] The bridge checks the sha256, or the expected text of the range, in the same call that writes.
- [ ] Dry run reply: planned true, matches, newText. No write. Apply needs a second call with confirm true, as in the rename unit.
- [ ] Tests: edit lands only inside the method; two members on one line; an expression-bodied method; a CRLF multi-line oldText; a match that straddles the method's last line; stale sha256 refused; dirty file refused; non-.cs refused; dry run leaves the hash unchanged; the outside copy is identical before and after; insert and delete refused in this mode.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 7: Docs and refusal wording
Status: pending
Depends: 1, 2, 3, 4, 5, 6

- [ ] Write the required statements for each file and check each one by reading it, not by grep alone: src/Common/src/Resources/mcp-tools.md (file_edit row, rename rule for .cs, method-scoped edit, preferred-IDE rule, file_read row); docs/Host-MCP/file-edit-contract.md (row 20, lines 25-33, 35, 44, 46-49: no backupPath, no file_edit rollback, other files changed, dryRun and planned reply, method-scoped edit, both IDEs); docs/Host-MCP/toolset-path-contract.md:33 (toolset path still refuses rename); docs/self_test.md:74; docs/ide-bridge.md:122 (findSymbol, file_read); docs/features.md:18; src/MCP/Core/src/FileEditTools.cs [Description] (lines 17-42) and the PlanIdeKindUnsupported message.
- [ ] Add a CHANGELOG entry.
- [ ] Undo is stated as verified only for what unit 8 checks. Until then the docs say undo is not verified.
- [ ] DocsMatchCodeTests passes. Lite gate green. Commit, push, merge into wip.

### Unit 8: Gate, install, live check, both IDEs
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7

- [ ] Lite gate green on the branch. Commit. Merge into local wip (no PR).
- [ ] Install: name the installers (scripts/update-vs-extension.ps1 and the VS Code equivalent) and check the installed versions. Record how to reinstall the previous build if the new one breaks the MCP server in use.
- [ ] Before closing any AiDevHelpers.MCP process, list the other open sessions that use it and say so. Close only with the person's yes in chat.
- [ ] Scratch solution: a new folder under F:\\scratch\\ with its own git repo, two projects, a string-literal copy of the name, an unrelated same-named identifier, a repeated line inside and outside a method.
- [ ] Run both IDEs explicitly: set preferredIde in the scratch repo's .claude/aidevhelpers.json, once for Visual Studio and once for VS Code.
- [ ] Positive: file_read, then rename dry run (hashes unchanged, reply names both files), then apply (reference changed, string and unrelated identifier unchanged, repeated line untouched, solution builds), then one method-scoped edit.
- [ ] Negative: dirty referencing file refused; file_read then an external change then a method edit (stale hash refused); overload selection; local-variable rename; rename with confirm omitted writes nothing; undo per IDE (document only what passes).
- [ ] Check the expected text on disk in every changed file, with all documents saved.
- [ ] Record the reply in this plan. Correct the docs from it. Close only the IDE instance the check launched.
- [ ] Done when all of these pass.
