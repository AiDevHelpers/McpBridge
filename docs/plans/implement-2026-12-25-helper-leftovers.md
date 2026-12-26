# Implement: Helper scan leftovers: SHA-256, test stand-ins, submodule pins
Plan: docs/plans/2026-12-25-helper-leftovers.md
Worktree: F:\source\McpBridge-wt\helper-leftovers
Branch: refactor/helper-leftovers

## Unit 1: Shared SHA-256 hex helper

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add `OfBytes(byte[])`, `OfStream(Stream)` and `OfFile(path)` to src/Common/src/Sha256Hex.cs beside `OfText`, all upper case. Write the tests in src/Common/tests/Sha256HexTests.cs first and record the red run.

Replace the direct `Convert.ToHexString(SHA256...)` / `ToHexStringLower` calls outside tests with these, keeping each output format exactly (callers add ToLowerInvariant and slicing themselves). Sites are the list in docs/plans/2026-12-25-helper-scan.md section 3. Add a ProjectReference to Common only where it adds no cycle; leave a site alone if its project should not depend on Common. Leave the Base64 and Base64url hashes (ClientTokenStore, AuthCodeStore, ShimAuth.Challenge), PBKDF2, signatures and offset overloads that hash into a partial digest alone. Do not touch scripts whose SHA-256 is pinned.

Check: solution build, tests of every touched project, lite gate.

## Unit 2: Shared test stand-ins

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Per test project, move identical copies into one shared file in that project (no new test-support project):
- `TextOfAsync` in src/Installers/Vs2026/Core/tests (23 files; variants with a name or path parameter keep it).
- Identity `IVaultProtector` stubs in src/MCP/Shim/tests (5 files).
- XOR `IKeyProtector` fakes in src/ScriptHelper/tests (4 identical files).
- `Quote` in src/Helpers/RoslynHelper/tests (7 files).
- `IGitRunner` fakes in src/Helpers/SourceControlHelper/tests: share only those with identical bodies (for example the dictionary-of-answers and no-op runners); leave runners with their own behaviour.

No production change and no change in what any test asserts. Check: the same test count passes before and after in each project.

## Unit 3: IdeHelpers and AgentHelpers submodule pins

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Move external/IdeHelpers and external/AgentHelpers to their origin/wip heads (the current pins are ancestors, so this is a fast-forward). ProcessHelpers is not in scope. Check: solution build and tests, lite gate. Commit only the two gitlinks, plus any compile fix the new heads need.
