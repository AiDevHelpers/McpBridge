# Method-scoped .cs edit and markdown section edits (depends on the router and rename plans)
State: draft

## Units

### Unit 1: replaceRange bridge action in both IDEs
Status: pending
Review: model=sonnet prompt=32dd813648ef
[high] Coordinates undefined (0- or 1-based, inclusive or exclusive end, column units for tabs and surrogate pairs) -- state the convention in protocol.md and add shared fixtures both bridges pass. [high] sha256 input undefined (disk bytes or buffer text; BOM, encoding, newline normalisation) so bridges and server can disagree -- define one hash; add a cross-bridge fixture with BOM, CRLF and UTF-16. [high] Tests require "non-zero occurrence refused" but occurrence is not an argument and unknown arguments are ignored -- list it as refused or drop the test. [medium] Zero or several matches in range, empty oldText, invalid or out-of-file ranges, and confirm false or omitted are unspecified -- specify each refusal and what matches, planned and changedLines contain; test each. [medium] "File changing between the two hash checks" does not say where the checks sit; a change after the second check is still overwritten -- define both points, write through the buffer or an atomic swap, and add a hook that changes the file between them. [medium] "A backup is written" would pass with the wrong content and has no restore path -- assert byte equality with the original; state location, naming, retention and restore steps. [medium] Dirty refusal changes existing apply, insert and delete behaviour, and "check the current reply first" has no pass criterion -- specify the reply shape; test through IdeEditApplier.Interpret; assert buffer and disk unchanged. [medium] Missing tests: identical text outside range left untouched; confirm omitted or false; stale but present sha256; file not open in the IDE; no trailing newline; CRLF oldText or newText against LF file -- add for both bridges. [low] Older-bridge test exercises only a faked reply -- make the fake ignore unknown arguments; assert no fallback to replaceInFile. [low] "Submodule steps as in the other plans" is not actionable and no real-IDE check is named -- write the steps and add a VS and VS Code bridge run after merging to wip.

- [ ] Name it replaceRange. Arguments: filePath, sha256, startLine, startColumn, endLine, endColumn, oldText, newText, confirm. Reply: ok, planned, matches, changedLines, and the hash of the text it parsed.
- [ ] Do not add arguments to replaceInFile: an older bridge ignores unknown arguments and would edit the whole file. An older bridge answers unknown action, and a refusal with a clear message is tested.
- [ ] Add replaceRange to conformance/protocol.md and the fixtures, the VS dispatch (IdeActions.cs), the VS Code extension and docs/ide-bridge.md.
- [ ] Both bridges refuse a dirty file for plain apply, insert and delete too (IdeActions.Documents.cs and ideActions.ts), returning ok false, with a test per bridge. Check the current replaceInFile reply first and that it stays compatible with IdeEditApplier.Interpret.
- [ ] The action does its own newline normalization and its own backup; a backup is written.
- [ ] Tests: sha256 missing refused; a non-zero occurrence refused; the file changing between the two hash checks; an older bridge answering unknown action; a match crossing either bound refused; match straddling the first line and start column; BOM and UTF-16 kept; newText with LF into CRLF; dirty refusal in both bridges for apply, insert and delete.
- [ ] Submodule steps as in the other plans. Lite gate green. Commit, push, merge into wip.

### Unit 2: Method-scoped .cs edit
Status: pending

- [ ] Depends on the rename plan (findSymbol and the preferred-IDE route).
- [ ] editAction method with filePath (not file), method, sha256 (required; missing refused), optional selector, oldText, newText, confirm. Dry run, or confirm not true, returns the plan and writes nothing; only confirm true writes.
- [ ] findSymbol returns the text hash it parsed; it must equal the caller's sha256, so a stale IDE workspace is refused.
- [ ] Accepted kinds: method, constructor, property and event accessors, operators, conversion operators, indexers, destructors, local functions. Refused: fields, types, events of the same name. Occurrence is not allowed in this mode.
- [ ] Several bodies (partial method) need a selector; a selector naming the wrong file is refused. Abstract or interface methods with no body are refused.
- [ ] Compile report: a method edit runs the same compile report as plain .cs apply, so a broken body does not report ok (decided: include it).
- [ ] Tests: edit lands only inside the method; two members on one line; expression-bodied; CRLF multi-line oldText; stale sha256 refused; dirty refused; non-.cs refused; dry run leaves the hash unchanged; same text inside and outside (outside copy identical before and after); confirm omitted writes nothing; each accepted and refused kind; ambiguous overloads without selector; partial method with two bodies; file changed between dry run and confirm; a broken body is refused by the compile report; a backup is written.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Markdown section edits
Status: pending

- [ ] Dependency: Markdig through Directory.Packages.props, checked with the dependency-selection skill first.
- [ ] Parameter table per operation. Replace section: heading, sha256, newText, confirm; replaces the heading line and its subsections. Insert: heading, sha256, newText, confirm; appends at the end of the section, after subsections. Replace text in section: heading, sha256, oldText, newText, confirm; exact-text replace inside the section. With no heading the existing legacy apply path runs, so there is no section to pick.
- [ ] Section end: runs until the next heading of the same or higher level, counting only headings in the same container (a quoted or list heading does not end a top-level section). Setext headings are two lines.
- [ ] A replacement or insert that adds a heading of the same or higher level is refused, and tested.
- [ ] Parser: Markdig with YAML front matter. The outline lists all headings as 1-based lines with level, text, line and endLine. A ranged read or an over-cap file returns the outline without lines.
- [ ] Heading match: case-insensitive, inline markup stripped, leading # ignored. Duplicates are refused and listed unless a line selector is given; a wrong line is refused.
- [ ] Tests: edit lands only in the section; duplicate refused and listed; line selector picks one; replace covers subsections; insert after subsections; outline lines and endLine; fenced code, ~~~ fences, indented code, HTML comments and front matter are not headings; ATX closing hashes; setext at a level boundary; non-ASCII text before a section (offset mapping); CRLF; LF input on CRLF; last section without trailing newline; BOM kept; backup written; several matches inside one section; a heading inside a replacement is refused; a .md edit with no heading still works through the legacy path; stale sha256 refused; missing heading refused; confirm omitted writes nothing; dry run leaves the hash unchanged.
- [ ] Lite gate green. Commit, push, merge into wip.
