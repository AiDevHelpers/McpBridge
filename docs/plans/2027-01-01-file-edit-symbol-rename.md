# file_edit renames .NET symbols through Roslyn
State: draft
Change: findSymbol replaces the listCodeElements lookup so locals and parameters are covered; units 1 and 2 become one red-then-green commit; the plan, generate, confirm, write pipeline and the reviewer findings are folded in.

## Units

### Unit 1: Red tests and findSymbol contract
Status: pending

- [ ] Add the findSymbol result type and a throwing stub, so the tests fail on assertions, not compile errors. Files: src/MCP/Core/src/IdeEditApplier.cs, src/Helpers/FileEditHelper/src/IIdeEditApplier.cs (new method with a refusing default).
- [ ] Write FileEditSymbolTests.cs (src/MCP/Core/tests/Services). Assert exact line and column for: plain declaration, attributed declaration with XML doc comment, Color Color, name inside a comment or string before the identifier, foo vs Foo (ordinal, no match), a class with one and with two constructors (resolves to the type), overloads (refused, each candidate's kind and line listed), field, local, parameter.
- [ ] Bridge failure tests: ok false, no reply, timeout, file not in solution, malformed candidates. Each passes the bridge error through, never reports no match.
- [ ] Assert the recorded bridge call: action findSymbol, full resolved file path, solutionPath, ide.
- [ ] Assert a file outside root is refused before any bridge call.
- [ ] Run the tests: they must fail on assertions. Commit red and green together as one commit after the lookup works (lite gate green).

### Unit 2: findSymbol in the VS bridge
Status: pending

- [ ] Add action findSymbol {file, name} in external/IdeHelpers (VS): parse the file, return each declaration whose identifier token equals name exactly (ordinal), with kind, line, column and containing type. Locals and parameters included. Constructors merged into their type when the type has the same name.
- [ ] Refuse a dirty (unsaved) file before the lookup, with the replaceInFile message.
- [ ] VS Code: refuse with a clear message (VS only in this plan).
- [ ] Apply lookup in MCP Core IdeEditApplier: returns candidates; zero or several is a refusal that lists kind and line of each.
- [ ] Lookup runs after LaunchAsync on apply. A dry run with no IDE open refuses with a message saying to open the IDE.
- [ ] Done when the unit 1 tests pass.

### Unit 3: Route .NET rename to renameSymbol
Status: pending

- [ ] FileEditPlanner.IdeRouted allows RenameOperation for .cs only. Other .NET extensions (.vb, .fs, .csproj, .sln, .resx, .xaml, .props) stay refused, no text fallback.
- [ ] dryRun true: findSymbol, then renameSymbol confirm false; return the plan (symbol, files). Send no confirm.
- [ ] dryRun false without confirm: same plan returned, nothing written. Apply needs a second call with confirm true, sent to renameSymbol confirm true.
- [ ] Generate and confirm pattern: where a local model generates the edit code, return the generated code to the calling AI for confirm; the calling AI may change it; write without a second confirm.
- [ ] Batch rename stays refused. wholeWordOnly false and replaceInComments true are refused for .NET.
- [ ] Toolset path (VisualStudio or VsCode toolset) keeps refusing rename: ToolsetFileEditMapper unchanged, with a test.
- [ ] Replace IdeApplyTests.Rename_on_a_dotnet_file_is_refused_at_confirm_not_written with tests: args sent, planner writes nothing, closed IDE launches only on apply, launch failure sends no rename, text file makes no bridge call.
- [ ] Failure paths: renameSymbol error or no IDE answer returns the error and changes no file; never falls back to the whole-word text write.
- [ ] Done when FileEditHelper tests and MCP Core tests pass.

### Unit 4: Docs and refusal wording
Status: pending

- [ ] src/Common/src/Resources/mcp-tools.md: file_edit row, refusal sentence, rename rule for .cs.
- [ ] docs/Host-MCP/file-edit-contract.md: row 20, rules at lines 25-33, 35, 44, 46-49. State: no backupPath, no file_edit rollback, changes files beyond filePath, undo via IDE undo group (verified in unit 4), dryRun result and reply shape.
- [ ] docs/Host-MCP/toolset-path-contract.md:33, docs/self_test.md:74, docs/ide-bridge.md:122 (add findSymbol), docs/features.md:18.
- [ ] src/MCP/Core/src/FileEditTools.cs [Description] (lines 17-42) and the PlanIdeKindUnsupported message.
- [ ] Done when grep finds no doc that still says .NET rename is refused, and DocsMatchCodeTests passes.

### Unit 5: Gate, merge, install, live check
Status: pending

- [ ] Lite gate green on the branch. Commit. Merge into local wip (no PR).
- [ ] Build and install from wip: close running AiDevHelpers.MCP processes; any UAC step needs the person's yes in chat first.
- [ ] Scratch solution: a new folder under F:\\scratch\\ with its own git repo and two projects. Declaration in one project, reference in the other, the same word in a string literal, and an unrelated same-named identifier.
- [ ] Live run through the MCP server: file_edit with editAction rename, root set to the scratch folder, on the standalone path. Record the server and toolset path.
- [ ] dryRun true first: every file hash unchanged; reply names both files. Then apply: the reference in the other project changed; string and unrelated identifier unchanged; solution builds.
- [ ] Record the reply in this plan. Correct the docs from it. Close only the IDE instance the check launched.
- [ ] Done when all of these pass.
