# file_edit renames .NET symbols through Roslyn
State: draft

## Units

### Unit 1: Failing tests for the symbol lookup
Status: pending

- [ ] Write the failing test: file_edit rename on a .cs file finds the one element whose name equals oldName in listCodeElements for that file.
- [ ] Write the failing test: it refuses with a clear message when no element matches, and when more than one does.
- [ ] Files: src/MCP/Core/tests/Services/FileEditSymbolTests.cs (new).
- [ ] Done when the tests fail for the right reason.

### Unit 2: Symbol lookup in file_edit
Status: pending

- [ ] Add the lookup: file and oldName in, one element's line and column out, using the bridge's listCodeElements.
- [ ] Files: src/MCP/Core/src/IdeEditApplier.cs and a helper beside it.
- [ ] Done when the lookup tests pass.

### Unit 3: Route .NET rename to renameSymbol
Status: pending

- [ ] For a .NET file, the rename action calls renameSymbol at the looked-up position. Plan first (confirm false); apply only with confirm.
- [ ] Text files keep the current whole-word rename.
- [ ] Files: src/Helpers/FileEditHelper/src/FileEditPlanner.cs, src/Helpers/FileEditHelper/src/FileEditService.cs.
- [ ] Done when a .NET rename reaches renameSymbol and a text rename does not.

### Unit 4: Docs for the rename route
Status: pending

- [ ] Update the file_edit row in src/Common/src/Resources/mcp-tools.md.
- [ ] Update the rename section of docs/Host-MCP/file-edit-contract.md: .NET renames go through renameSymbol; text renames unchanged.
- [ ] Done when DocsMatchCodeTests passes.

### Unit 5: Tests, gate and live check
Status: pending

- [ ] MCP Core tests green and the lite gate green.
- [ ] One live rename through the bridge in a scratch solution on F:\; record the reply in this plan.
- [ ] Done when all of these pass.
