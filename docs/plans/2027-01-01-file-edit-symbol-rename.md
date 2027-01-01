# file_edit renames .NET symbols through Roslyn
State: draft
Change: findSymbol replaces the listCodeElements lookup so locals and parameters are covered; units 1 and 2 become one red-then-green commit; the plan, generate, confirm, write pipeline and the reviewer findings are folded in.
Change: Add file_read as unit 1: a read-only tool returning a well-formed JSON payload (path, encoding, line endings, sha256, numbered lines, optional range) that the calling AI uses to build file_edit and rename calls. The later units renumber.
Change: Add a body-edit unit: replace text inside one method, scoped by findSymbol's start and end lines and guarded by file_read's sha256. findSymbol now also returns the end line of each declaration. Later units renumber.
Change: Honor the repo's preferred IDE (.claude/aidevhelpers.json) and support VS Code as well as Visual Studio: findSymbol and the rename and method-edit routes go to whichever IDE is picked, and the VS Code bridge gets findSymbol too. The VS-only refusals are removed.
Concurrency: 5b1f80d55be6

## Units

### Unit 1: file_read tool with a well-formed payload
Status: pending
Depends: none

- [ ] Add a read-only MCP tool file_read (path, optional startLine and endLine). Files: src/MCP/Core/src (new FileReadTools.cs) and the tool list in src/Common/src/Resources/mcp-tools.md.
- [ ] Reply is JSON: path (full), encoding, lineEndings (LF or CRLF), bytes, sha256 of the file bytes, lineCount, range {startLine, endLine}, lines [{n, text}].
- [ ] Refuse a path outside root, a binary file, and a file over the size cap, each with a clear message.
- [ ] Tests: exact payload shape; sha256 matches the bytes on disk; CRLF detected; a range returns only those lines with correct numbers; outside-root and binary refused; the reply parses as JSON.
- [ ] Done when the tests pass and the lite gate is green. Commit with the plan.

### Unit 2: Red tests and findSymbol contract
Status: pending
Depends: none

- [ ] Add the findSymbol result type (line, column, endLine, kind, containing type) and a throwing stub, so the tests fail on assertions, not compile errors. Files: src/MCP/Core/src/IdeEditApplier.cs, src/Helpers/FileEditHelper/src/IIdeEditApplier.cs (new method with a refusing default).
- [ ] Write FileEditSymbolTests.cs (src/MCP/Core/tests/Services). Assert exact line, column and endLine for: plain declaration, attributed declaration with XML doc comment, Color Color, name inside a comment or string before the identifier, foo vs Foo (ordinal, no match), a class with one and with two constructors (resolves to the type), overloads (refused, each candidate's kind and line listed), field, local, parameter.
- [ ] Run the same cases for both IDEs: a VisualStudio reply and a VsCode reply, with the shapes the bridges return.
- [ ] Bridge failure tests: ok false, no reply, timeout, file not in solution, malformed candidates. Each passes the bridge error through, never reports no match.
- [ ] Assert the recorded bridge call: action findSymbol, full resolved file path, solutionPath, ide picked by the preferred-IDE rule.
- [ ] Assert a file outside root is refused before any bridge call.
- [ ] Run the tests: they must fail on assertions. Commit red and green together as one commit after the lookup works (lite gate green).

### Unit 3: findSymbol in both IDE bridges
Status: pending
Depends: 2

- [ ] Check first whether the VS Code bridge already has renameSymbol and listCodeElements (src/Installers/VsCode, languageActions.ts). Record what exists in this plan before coding.
- [ ] Add action findSymbol {file, name} to the VS bridge (external/IdeHelpers): parse the file, return each declaration whose identifier token equals name exactly (ordinal), with kind, line, column, endLine and containing type. Locals and parameters included. Constructors merged into their type when the type has the same name.
- [ ] Add the same findSymbol action to the VS Code bridge, with the same reply shape.
- [ ] Refuse a dirty (unsaved) file before the lookup, in both IDEs, with the replaceInFile message.
- [ ] Apply lookup in MCP Core IdeEditApplier: returns candidates; zero or several is a refusal that lists kind and line of each.
- [ ] Lookup runs after the IDE launch on apply. A dry run with no IDE open refuses with a message saying to open the IDE.
- [ ] Done when the unit 2 tests pass in both IDEs.

### Unit 4: Route .NET rename through the preferred IDE
Status: pending
Depends: 2, 3

- [ ] Route through the IDE picked by the preferred-IDE rule (repo .claude/aidevhelpers.json, then an explicit ide or instancePid). Launch the preferred IDE when none is open, as IdeEditApplier does today.
- [ ] FileEditPlanner.IdeRouted allows RenameOperation for .cs only. Other .NET extensions (.vb, .fs, .csproj, .sln, .resx, .xaml, .props) stay refused, no text fallback.
- [ ] dryRun true: findSymbol, then renameSymbol confirm false; return the plan (symbol, files). Send no confirm.
- [ ] dryRun false without confirm: same plan returned, nothing written. Apply needs a second call with confirm true, sent to renameSymbol confirm true.
- [ ] Generate and confirm pattern: where a local model generates the edit code, return the generated code to the calling AI for confirm; the calling AI may change it; write without a second confirm.
- [ ] Batch rename stays refused. wholeWordOnly false and replaceInComments true are refused for .NET.
- [ ] Toolset path keeps refusing rename: ToolsetFileEditMapper unchanged, with a test.
- [ ] Replace IdeApplyTests.Rename_on_a_dotnet_file_is_refused_at_confirm_not_written with tests: args sent, planner writes nothing, closed IDE launches only on apply, launch failure sends no rename, text file makes no bridge call, VS Code picked when the repo prefers it.
- [ ] Failure paths: renameSymbol error or no IDE answer returns the error and changes no file; never falls back to the whole-word text write.
- [ ] Done when FileEditHelper tests and MCP Core tests pass.

### Unit 5: Edit text inside one method body
Status: pending
Depends: 1, 2, 3, 4

- [ ] Add a file_edit mode that names a method (file, method name). It finds the declaration with findSymbol in the preferred IDE and limits the replace to lines line through endLine, so text outside that method is never matched or changed.
- [ ] Guard: the caller passes the sha256 from file_read. Refuse when the file on disk no longer matches it, with the current hash in the message.
- [ ] Replace uses the existing exact-text replace inside that range. Zero or several matches in the method are refused with the match lines listed.
- [ ] .NET files route through the preferred IDE's replaceInFile with the range applied; the refusal rules for dirty files stay.
- [ ] Dry run returns the matches and the new text for the method without writing. Apply writes only on a second call, as in unit 4.
- [ ] Tests: edit lands only inside the method; a same-text match outside the method is untouched; stale sha256 refused; zero and several matches refused; a method declared with an attribute and XML doc comment is scoped from its declaration line; the VS Code path works too.
- [ ] Done when FileEditHelper tests and MCP Core tests pass.

### Unit 6: Docs and refusal wording
Status: pending
Depends: 1, 2, 3, 4, 5

- [ ] src/Common/src/Resources/mcp-tools.md: file_edit row, refusal sentence, rename rule for .cs, method-scoped edit, preferred-IDE rule; file_read row.
- [ ] docs/Host-MCP/file-edit-contract.md: row 20, rules at lines 25-33, 35, 44, 46-49. State: no backupPath, no file_edit rollback, changes files beyond filePath, undo via IDE undo group (verified in unit 6), dryRun result and reply shape, method-scoped edit, both IDEs.
- [ ] docs/Host-MCP/toolset-path-contract.md:33, docs/self_test.md:74, docs/ide-bridge.md:122 (add findSymbol for both IDEs), docs/features.md:18.
- [ ] src/MCP/Core/src/FileEditTools.cs [Description] (lines 17-42) and the PlanIdeKindUnsupported message.
- [ ] Done when grep finds no doc that still says .NET rename is refused, and DocsMatchCodeTests passes.

### Unit 7: Gate, merge, install, live check
Status: pending
Depends: 1, 2, 3, 4, 5, 6

- [ ] Lite gate green on the branch. Commit. Merge into local wip (no PR).
- [ ] Build and install from wip: close running AiDevHelpers.MCP processes; any UAC step needs the person's yes in chat first.
- [ ] Scratch solution: a new folder under F:\\scratch\\ with its own git repo and two projects. Declaration in one project, reference in the other, the same word in a string literal, and an unrelated same-named identifier. A method with a repeated line inside and outside it.
- [ ] Live run through the MCP server for each IDE the repo prefers: file_read on the declaration file first, then file_edit with editAction rename, root set to the scratch folder, on the standalone path. Record the server, toolset path and IDE. Then one method-scoped edit.
- [ ] dryRun true first: every file hash unchanged; reply names both files. Then apply: the reference in the other project changed; string and unrelated identifier unchanged; the repeated line outside the method untouched; solution builds.
- [ ] Record the reply in this plan. Correct the docs from it. Close only the IDE instance the check launched.
- [ ] Done when all of these pass.
