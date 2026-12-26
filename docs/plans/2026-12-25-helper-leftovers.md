# Helper scan leftovers: SHA-256, test stand-ins, submodule pins
State: implementing
Branch: refactor/helper-leftovers
Worktree: F:\source\McpBridge-wt\helper-leftovers

## Units

### Unit 1: Shared SHA-256 hex helper
Status: done
Review: model=sonnet prompt=d82782826d1d
[high] Stored or compared hashes lack golden-value tests: add exact-value tests before swapping (SecretManifest, ExecutablePinner, CodeIndex, SemanticIndexService, InstructionOptimizerService, PlanTools.ReviewHash, ShimAuth, SecretVault mutex). [high] Fingerprint.cs has its own Sha256Hex method: qualify as Common.Sha256Hex inside that class. [medium] Scan list is incomplete: FileEditPlanner, InstructionCacheService, DeduplicationStage, CodeBlockCollapsingStage are also sites; UpdatePackageVerifier is async, leave it. [medium] Async reads stay async and call OfBytes; keep File.Exists guards; callers lower-case where the old output was lower. [medium] MCP/Shim is a thin exe with no references: leave it. Updates has none either: leave it. LogHelper partial digests: leave.
Commit: d30c9097

Add `OfBytes(byte[])`, `OfStream(Stream)` and `OfFile(path)` to src/Common/src/Sha256Hex.cs beside `OfText`, all upper case. Write the tests in src/Common/tests/Sha256HexTests.cs first and record the red run.

Replace the direct `Convert.ToHexString(SHA256...)` / `ToHexStringLower` calls outside tests with these, keeping each output format exactly (callers add ToLowerInvariant and slicing themselves). Sites are the list in docs/plans/2026-12-25-helper-scan.md section 3. Add a ProjectReference to Common only where it adds no cycle; leave a site alone if its project should not depend on Common. Leave the Base64 and Base64url hashes (ClientTokenStore, AuthCodeStore, ShimAuth.Challenge), PBKDF2, signatures and offset overloads that hash into a partial digest alone. Do not touch scripts whose SHA-256 is pinned.

Check: solution build, tests of every touched project, lite gate.

### Unit 2: Shared test stand-ins
Status: in progress
Review: model=sonnet prompt=cdb9feafc81c
[medium] TextOfAsync: move only the 21 identical copies (internal static class + global using static); leave the two name/path variants. [medium] XOR fakes: name the shared one XorKeyProtector so differently-behaving FakeProtector types do not shadow it. [medium] IGitRunner: share the recording dictionary runner (Git in CleanupPublish, WorktreeOwnChat, WorktreeScanGap, CleanupService, WorktreeOwnership, WorktreeSnapshot; Fixed; FakeGit in CleanupScan) and the always-success runner (NoopRunner x2, Ok, OkRunner); leave the rest. [medium] Record passed and skipped counts per project before the first edit and compare. [low] Quote file must not sit under Fixtures.

Per test project, move identical copies into one shared file in that project (no new test-support project):
- `TextOfAsync` in src/Installers/Vs2026/Core/tests (23 files; variants with a name or path parameter keep it).
- Identity `IVaultProtector` stubs in src/MCP/Shim/tests (5 files).
- XOR `IKeyProtector` fakes in src/ScriptHelper/tests (4 identical files).
- `Quote` in src/Helpers/RoslynHelper/tests (7 files).
- `IGitRunner` fakes in src/Helpers/SourceControlHelper/tests: share only those with identical bodies (for example the dictionary-of-answers and no-op runners); leave runners with their own behaviour.

No production change and no change in what any test asserts. Check: the same test count passes before and after in each project.

### Unit 3: IdeHelpers and AgentHelpers submodule pins
Status: done
Review: model=sonnet prompt=3294304e45bd
[medium] AgentHelpers now caps the context budget at the client's: add an AgentFormattingTests case pinning a client-capped budget. [medium] IdeHelpers changes VS extension behaviour (replace-in-files, search timeouts): after the merge to wip, reinstall the extension and smoke-test. [low] Run the full solution tests, not test_affected. Fast-forward the submodule branches and push them before the superproject.
Commit: 62274f7d

Move external/IdeHelpers and external/AgentHelpers to their origin/wip heads (the current pins are ancestors, so this is a fast-forward). ProcessHelpers is not in scope. Check: solution build and tests, lite gate. Commit only the two gitlinks, plus any compile fix the new heads need.
