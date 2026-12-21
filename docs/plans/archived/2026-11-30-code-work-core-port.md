# Implementation plan: code_work core port (CodeWorkHelper)

Source root (read-only): `F:\aidevhelpers\AiDevHelpers\AiDevHelpers.Core\AiDevHelpers.CodeHelper\` = `SRC`.
Source tests (read-only): `F:\aidevhelpers\AiDevHelpers\AiDevHelpers.Core\AiDevHelpers.CodeHelper.Tests\Services\` = `SRCTESTS`.
Work location (user decision): this worktree `F:\source\McpBridge\.claude\worktrees\code-work-core-db7558`, branch `claude/code-work-core-db7558`, rebased onto origin/wip (fd08fa8), MCP Core 601/601 verified. Merge target (user decision): `wip`, merged `--no-ff` in the checked-out `wip` at `F:\aidevhelpers\wip`. Helper root: `src/Helpers/CodeWorkHelper/` = `H` (relative to the work location).
Root namespace everywhere: `AiDevHelpers.Helpers.CodeWorkHelper` (one namespace; folders do not add namespaces, like BookmarkHelper).
Project names: `AiDevHelpers.Helpers.CodeWorkHelper` (src), `AiDevHelpers.Helpers.CodeWorkHelper.Tests` (tests).

Rules for every unit: code edits via AiDevHelpers `edit_file` (placeholder first: `printf '// placeholder\n' > path` in Bash, then apply `// placeholder`). Non-code files (csproj, md, resx, yml, slnx) may use the same flow if AiDevHelpers accepts them; otherwise note it in the dogfood log and use Write. LF endings. Commit message written to a file, `git commit -F`. Git writes via `git_plan` then `git_confirm`. Commit footer: follow the approved plan (reminder-mandated trailer only); NOTE the user CLAUDE.md says no Claude attribution, so confirm which wins before the first commit (UNVERIFIED which takes precedence).

## Sonnet review (read-only) folded in
- No blocking findings. Applied: aliases for FileEditHelper types (3.3), MCP Core csproj name (5.2). Confirmed: SelfTestTools.HelperNames is a hard-coded array, so no MCP Core edit for finding 11 (1.2 and 5.5 need no change); the wip resx strings match the PatchEngine test asserts (3.5); ci.yml, slnx and README line numbers match.

## Findings from source verification (changes vs the approved plan)

These are facts found in source that the approved plan did not list. Each is handled in the unit named.

1. **PatchEngine needs `WorkspacePathGuard` and `PathCheck`** (SRC `Patching/PatchEngine.cs:54`, using `AiDevTools.AiDevHelpers.Utilities.Services`). The approved plan said that using is simply dropped. It cannot be: the type is used. wip already has both in `src/Helpers/FileEditHelper/src/WorkspacePathGuard.cs` (public, namespace `AiDevHelpers.Helpers.FileEditHelper`, same `Resolve(path, root, params extraRoots)` shape and `PathCheck(Ok, FullPath, Error)`). Fix: `ProjectReference` from the CodeWorkHelper src csproj to FileEditHelper (unit 1) and `using AiDevHelpers.Helpers.FileEditHelper;` in PatchEngine (unit 3). This reuses code and does not touch the FileEditHelper-vs-PatchEngine question (PatchEngine stays as-is).
2. **`IFileReindexer.IndexFileAsync` returns `IndexStats`** (SRC `Indexing/IFileReindexer.cs`). Port `SRC Models/Index/IndexStats.cs` too (unit 2). `SymbolEntry.Kind` is `SymbolKind`; port `SRC Models/Index/SymbolKind.cs` too.
3. **`PlanBuilder` also uses `DependencyTrackingService.GetFileDependenciesAsync`** (SRC `Planning/PlanBuilder.cs:149`), not listed in the approved plan. The source method always returns empty (its own doc note). User decision: DROP the call. PlanBuilder loses the dependency block (lines 146-154); `ISymbolLookup` has only `FindSymbolAsync`. Unit 4 steps 4.3 and 4.9 are updated to match.
4. **`PlanBuilder` and `ResearchContextService` take `OllamaService`** and call `CallModelAsync(model, prompt, system, ct)` / `CallModelAsync(model, prompt, ct)`; those call sites change to `ICodeWorkModel.CallModelAsync(role, system, prompt, ct)`. Roles: PlanBuilder uses `planner` (was `_ollama.EffectiveModel`, `PlanBuilder.cs:193`); ResearchContextService uses `draft` (was literal `"HelperModel:draft"`, `ResearchContextService.cs:210`, no system prompt: pass `""`). `EffectiveModel` on the interface is read by no ported call site once PlanBuilder uses roles; keep it on the interface per the approved plan and use it in the adapter only (UNVERIFIED that nothing else reads it).
5. **Latent source bug, ported as-is:** `PlanBuilder.RawStep.Confidence` is declared `{ get; } = 0.5` (SRC `PlanBuilder.cs:299`). System.Text.Json does not set get-only properties, so every parsed step gets confidence 0.5, below the 0.65 default threshold, so every step becomes `RequiresAIHelp`. Per "PatchEngine as-is" spirit, port unchanged and pin it with a characterization test (unit 4). Do not fix without asking the user. Not verified at runtime (UNVERIFIED until the unit-4 test runs).
6. **User-facing text:** PatchEngine returns ~17 English error strings in `PatchResult.Error` (e.g. `File not found: {0}`, `Anchor not found in {0}: '{1}'`, lines 64-352), PlanExecutor 4, PlanBuilder `BuildHandoffPrompt` and summary lines. `HardCodedStringTests` (`src/MCP/Core/tests/Tools/HardCodedStringTests.cs`) scans every `src/Helpers/*/src` and will fail on multi-word literals. Plan: move user-facing messages to `Resources/Strings.resx`; LLM prompt text and keyword lists go in `src/MCP/Core/tests/Tools/hardcoded-strings-allowlist.txt` as `CodeWorkHelper|literal` with a `#` reason line above (format verified from the file header). Exact set is found by running the scan in unit 5 (UNVERIFIED which literals the scanner flags).
7. **Package versions:** no `Directory.Packages.props` exists. Root `Directory.Build.props` only sets `RunSettingsFilePath`. Versions are pinned per csproj. Helpers use `Microsoft.Extensions.Logging.Abstractions` `10.0.15` (TerminalControl, LogHelper) and Common uses `Microsoft.Extensions.Options` `10.0.15`. Use `10.0.15` for both. Test packages (BookmarkHelper tests csproj): `Microsoft.NET.Test.Sdk 18.12.0`, `xunit 2.9.3`, `xunit.analyzers 1.18.0`, `xunit.runner.visualstudio 4.0.1`. (Source tests use 3.1.5 runner and 10.0.9 extensions: do not copy.)
8. **ci.yml line 159 is malformed:** the FileEditHelper, ContainerHelper and WslHelper `dotnet pack` commands are on one line (pre-existing). Do not repair it in this change; insert the new pack line after line 157 (BookmarkHelper) as its own line. CI build/test use `AiDevHelpers.slnx` (ci.yml lines 32, 40, 59) so a slnx entry is enough for build and test.
9. **Adapter project reference:** the `ICodeWorkModel` adapter over `ModelServerClient` needs a `ProjectReference` to `src/Helpers/ModelServerHelper/src/AiDevHelpers.Helpers.ModelServerHelper.csproj`. `ModelServerClient` is `sealed` with a primary constructor `(HttpClient, Uri, TimeProvider, TimeSpan)`; `PickModelAsync` and `GenerateAsync` are non-virtual, so adapter tests drive it through an `HttpMessageHandler` fake (pattern: `src/Helpers/ModelServerHelper/tests/FakeHandler.cs`, `internal`, so re-create a small copy in CodeWorkHelper tests rather than referencing it).
10. **Source tests exist for PatchEngine:** `SRCTESTS/PatchEngineTests.cs` (9 test cases: 6 `[Fact]` plus 2 `[Theory]` with data rows) and `SRCTESTS/PatchOperationTests.cs` (11 `[Fact]`). Port both rather than writing new ones (unit 3). Counts are `[Fact]`/`[Theory]` attributes, not run results.
11. **SelfTest:** `SelfTestCoverageTests.EveryHelperEmbedsASelfTest` iterates `SelfTestTools.HelperNames` (`src/MCP/Core/src/SelfTestTools.cs`). UNVERIFIED whether that list is a hard-coded array (then CodeWorkHelper is not in it and no MCP Core change is needed) or derived from references. Unit 1 reads `SelfTestTools.cs` before deciding; no MCP Core edit unless the test fails.
12. No submodules were checked (UNVERIFIED); unit 1 runs `git submodule status` in the worktree. Worktree base: `F:\aidevhelpers\wip` is the checked-out `wip`; another worktree exists at `F:\aidevhelpers\wip-worktree` (branch `feat/modelserver-file-edit`), do not touch it.

---

## Unit 1: Setup (skeleton, solution, CI, README)

Commit subject: `Add CodeWorkHelper skeleton and register it in the solution, CI and README`

- [ ] 1.1 Worktree (replaced by user decision): work in the current worktree on `claude/code-work-core-db7558`, already rebased onto origin/wip. Do not create another worktree. Run `git submodule status`; if any submodule exists, branch it too with the same name (global rule).
- [ ] 1.2 Read `src/MCP/Core/src/SelfTestTools.cs` (resolve finding 11). Record the answer in the unit notes.
- [ ] 1.3 Create `H/src/AiDevHelpers.Helpers.CodeWorkHelper.csproj`, modelled on `src/Helpers/BookmarkHelper/src/AiDevHelpers.Helpers.BookmarkHelper.csproj` (verified contents): `net10.0`, `PackageId AiDevHelpers.Helpers.CodeWorkHelper`, `IsPackable true`, `Authors AiDevHelpers`, `RepositoryUrl https://github.com/AiDevHelpers/McpBridge`, `Description` "AiDevHelpers CodeWorkHelper library: patch engine, planning and research for code_work.", `Nullable enable`, `ImplicitUsings enable`, `DefaultItemExcludes $(DefaultItemExcludes);bin\**;obj\**`, `<PackageReference Update="Nerdbank.GitVersioning" Version="3.10.94" />`, `<EmbeddedResource Include="SelfTest.md" LogicalName="AiDevHelpers.SelfTest.md" />`. Add:
  - `<PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.15" />`
  - `<PackageReference Include="Microsoft.Extensions.Options" Version="10.0.15" />`
  - `<ProjectReference Include="..\..\FileEditHelper\src\AiDevHelpers.Helpers.FileEditHelper.csproj" />`
  - `<ProjectReference Include="..\..\ModelServerHelper\src\AiDevHelpers.Helpers.ModelServerHelper.csproj" />`
  - `Resources/Strings.resx` needs no item (SDK embeds it by default, as in BookmarkHelper, which has no explicit item; UNVERIFIED that the manifest name resolves to `AiDevHelpers.Helpers.CodeWorkHelper.Resources.Strings`, confirmed in 1.6).
- [ ] 1.4 Create `H/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj`, modelled on the BookmarkHelper tests csproj: `net10.0`, `Nullable`, `ImplicitUsings`, `IsPackable false`, `IsTestProject true`, `ProjectReference ..\src\AiDevHelpers.Helpers.CodeWorkHelper.csproj`, the four test packages at the versions in finding 7, plus `Microsoft.Extensions.Logging.Abstractions 10.0.15` (for `NullLogger`; also flows transitively, add explicitly for clarity). Also `ProjectReference` to FileEditHelper is transitive; do not repeat.
- [ ] 1.5 Create `H/src/SelfTest.md`. Style from `src/Helpers/FileEditHelper/src/SelfTest.md` (header `# CodeWorkHelper self test`, `Tools:` line, `## Full self test`). Content: `Tools: none yet (library only; the code_work MCP tools are a later slice).` plus one line saying the library is covered by `dotnet test` on its tests project. Non-empty, so `EveryHelperEmbedsASelfTest` passes if the helper is listed.
- [ ] 1.6 Create `H/src/Strings.cs` copying `src/Helpers/BookmarkHelper/src/Strings.cs` (verified: `internal static class Strings`, `ResourceManager("AiDevHelpers.Helpers.BookmarkHelper.Resources.Strings", ...)`, `Get`, `Format`), changing namespace and the manager name to `AiDevHelpers.Helpers.CodeWorkHelper.Resources.Strings`. Create `H/src/Resources/Strings.resx` with the resheader block copied from BookmarkHelper's resx (verified) and one placeholder entry `<data name="Placeholder" ...>` removed again in unit 3 when real entries land. (A resx with no `data` is legal; use the placeholder only if the build complains.)
- [ ] 1.7 Create placeholder source `H/src/CodeWorkOptions.cs` with `// placeholder`, then apply the real record (this is the one real code step in unit 1, so the helper builds with content):
  ```csharp
  namespace AiDevHelpers.Helpers.CodeWorkHelper;
  public sealed record CodeWorkOptions
  {
      public double ConfidenceThreshold { get; init; } = 0.65;
      public double ModelCallThreshold { get; init; } = 0.55;
      public int MaxPlanSteps { get; init; } = 30;
      public bool RequireAnchorMatch { get; init; } = true;
      public string BackupPath { get; init; } = ".aidevhelpers/backups";
  }
  ```
  Defaults copied from `SRC Configuration/CodeHelperConfig.cs` (verified: 0.65, 0.55, 30, true, `.aidevhelpers/backups`). Open point: keep the `.aidevhelpers/backups` default or change to an AiDevHelpers folder name. Not decided in the approved plan; port the value unchanged and list it for the user in the final report (UNVERIFIED preference). `IOptions<CodeWorkOptions>` stays the ctor parameter, so a class (not record struct) is required: a sealed record works with `Options.Create`.
- [ ] 1.8 Edit `AiDevHelpers.slnx`: after the `/Helpers/BookmarkHelper/` folder block (lines 59-62), insert
  ```xml
    <Folder Name="/Helpers/CodeWorkHelper/">
      <Project Path="src/Helpers/CodeWorkHelper/src/AiDevHelpers.Helpers.CodeWorkHelper.csproj" />
      <Project Path="src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj" />
    </Folder>
  ```
  Keep the file's existing indent (two spaces for `<Folder>`, four for `<Project>`, verified from lines 59-62).
- [ ] 1.9 Edit `.github/workflows/ci.yml`: insert after line 157 (BookmarkHelper pack line) a new line with the same indent (10 spaces) and form: `dotnet pack src/Helpers/CodeWorkHelper/src/AiDevHelpers.Helpers.CodeWorkHelper.csproj -c Release -o artifacts -p:Version="$VERSION"`. Do not touch the malformed line 159 (finding 8). Re-read lines 150-162 after the edit to confirm nothing else moved.
- [ ] 1.10 Edit `README.md`: add after line 17 (BookmarkHelper bullet): ``- `src/Helpers/CodeWorkHelper` — patch engine, planner and research-context library behind the planned code_work tool; the symbol index is not wired yet.``
- [ ] 1.11 Add one smoke test so the tests project is not empty: `H/tests/OptionsTests.cs`, `CodeWorkOptions_Defaults_MatchTheSourceConfig` asserting the five defaults.

Verify:
```
dotnet build src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj -c Debug
dotnet test  src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj --no-build
```
(or `ide_build` / `ide_run_tests` / `test_affected` from aidevtools first). Expect: 0 warnings from the new projects, 1 test passing. Also confirm the embedded names: after build, check the assembly manifest has `AiDevHelpers.SelfTest.md` and `AiDevHelpers.Helpers.CodeWorkHelper.Resources.Strings.resources` (e.g. `ide_list_code_elements` or a tiny reflection check in a test; if neither is available mark UNVERIFIED and let unit 3's first `Strings.Get` test prove it).
Diff check: `git diff --stat` shows only the 8 files above plus slnx, ci.yml, README.

---

## Unit 2: Models

Commit subject: `Port patch, planning and index-entry models into CodeWorkHelper`

Create each target as a placeholder, then apply the ported text. Change in every file: replace `namespace AiDevTools.AiDevHelpers.CodeHelper.Models.<X>;` with `namespace AiDevHelpers.Helpers.CodeWorkHelper;`, and delete the `using AiDevTools.AiDevHelpers.CodeHelper.Models.Patch;` lines (same namespace now). Keep file-scoped namespace and file bodies otherwise unchanged. Files:

- [ ] 2.1 `SRC Models/Patch/PatchOperation.cs` (13 lines) to `H/src/Models/Patch/PatchOperation.cs`
- [ ] 2.2 `SRC Models/Patch/ReplaceOperation.cs` (10) to `H/src/Models/Patch/ReplaceOperation.cs`
- [ ] 2.3 `SRC Models/Patch/InsertOperation.cs` (16) to `H/src/Models/Patch/InsertOperation.cs`
- [ ] 2.4 `SRC Models/Patch/DeleteOperation.cs` (9) to `H/src/Models/Patch/DeleteOperation.cs`
- [ ] 2.5 `SRC Models/Patch/RenameOperation.cs` (11) to `H/src/Models/Patch/RenameOperation.cs`
- [ ] 2.6 `SRC Models/Patch/PatchResult.cs` (12) to `H/src/Models/Patch/PatchResult.cs`
- [ ] 2.7 `SRC Models/Planning/CodePlan.cs` (15) to `H/src/Models/Planning/CodePlan.cs`
- [ ] 2.8 `SRC Models/Planning/PlanStep.cs` (33; also holds `enum PlanStepStatus`) to `H/src/Models/Planning/PlanStep.cs`
- [ ] 2.9 `SRC Models/Planning/PlanTaskKind.cs` (16) to `H/src/Models/Planning/PlanTaskKind.cs`
- [ ] 2.10 `SRC Models/Planning/StepExecutionResult.cs` (17) to `H/src/Models/Planning/StepExecutionResult.cs`
- [ ] 2.11 `SRC Models/Index/SymbolEntry.cs` (27) to `H/src/Models/Index/SymbolEntry.cs`
- [ ] 2.12 `SRC Models/Index/SymbolKind.cs` (21) to `H/src/Models/Index/SymbolKind.cs` (finding 2)
- [ ] 2.13 `SRC Models/Index/IndexStats.cs` (22; override `ToString` uses `$"..."` with format `F1`) to `H/src/Models/Index/IndexStats.cs` (finding 2). Its `ToString` text is a log-style summary; if the string scan flags it, allowlist in unit 5 rather than resx (not shown to users).
- [ ] 2.14 Model tests, `H/tests/ModelTests.cs` (the models are records, so test value semantics and defaults):
  - `PlanStep_Defaults_StatusPendingAndNotesEmpty` (verified defaults: `Status = Pending`, `Notes = []`, `Description = ""`).
  - `PatchOperations_WithExpression_CopiesAndChangesOneField` (`ReplaceOperation r with { NewText = ... }` is used by PlanExecutor, so it must compile and copy; read the exact property names from the ported files before writing).
  - `SymbolEntry_Defaults_AreEmptyStringsAndUnknownKindIsAvailable` (`SymbolKind.Unknown` exists, verified).
  - `IndexStats_ToString_ShowsCountsAndPrunedSuffixOnlyWhenPruned`.
  Property names beyond those verified above (PatchOperation: `FilePath`, `Description`, `DryRun`; ReplaceOperation: `OldText`, `NewText`, `Occurrence`; InsertOperation: `Anchor`, `Content`; DeleteOperation: `Pattern`; RenameOperation: `OldName`, `NewName`; PatchResult: `Success`, `FilePath`, `LinesChanged`, `WasDryRun`, `Description`, `BackupPath`, `Error`) are taken from usage in PatchEngine/PlanBuilder, not from reading each model file: UNVERIFIED until the model files are read at port time.

Verify:
```
dotnet build src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj
dotnet test  src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj --no-build
```
Expect: builds with no warnings (the source sets analyzers; check `ide_get_build_diagnostics`), model tests plus the unit-1 test pass. `git diff --stat` shows only `H/src/Models/**` and `H/tests/ModelTests.cs`.

---

## Unit 3: Patch engine (PatchEngine as-is, IFileReindexer no-op)

Commit subject: `Port PatchEngine with a no-op file reindexer and its tests`

- [ ] 3.1 `SRC Indexing/IFileReindexer.cs` (14 lines) to `H/src/Indexing/IFileReindexer.cs`. Change: namespace to `AiDevHelpers.Helpers.CodeWorkHelper`; drop the two usings; fix the XML doc, which cites `WorkspaceIndexService` (not ported): reword to "the workspace index service that a later slice adds". Signature unchanged: `Task<IndexStats> IndexFileAsync(string root, string relPath, CancellationToken ct = default)`.
- [ ] 3.2 New file `H/src/Indexing/NoOpFileReindexer.cs` (no source file): `public sealed class NoOpFileReindexer : IFileReindexer` returning `Task.FromResult(new IndexStats())`. Class comment: "The symbol index is deferred; this keeps PatchEngine's re-index call a no-op until a later slice adds the real index." (user-facing? No, a code comment.)
- [ ] 3.3 `SRC Patching/PatchEngine.cs` (492 lines) to `H/src/Patching/PatchEngine.cs`. Changes only:
  - usings: drop the four `AiDevTools.*` usings (lines 1-4); add aliases instead of a plain using (review: FileEditHelper also declares `ReplaceOperation`, `InsertOperation`, `DeleteOperation`, `RenameOperation`, so a plain using is ambiguous): `using WorkspacePathGuard = AiDevHelpers.Helpers.FileEditHelper.WorkspacePathGuard;` and `using PathCheck = AiDevHelpers.Helpers.FileEditHelper.PathCheck;`. Keep `Microsoft.Extensions.Logging`, `Microsoft.Extensions.Options`, `System.*`.
  - namespace (line 13) to `AiDevHelpers.Helpers.CodeWorkHelper;`.
  - `CodeHelperConfig _config` (line 36) to `CodeWorkOptions _config`; ctor parameter `IOptions<CodeHelperConfig> config` to `IOptions<CodeWorkOptions> config` (lines 40-46). Uses at lines 206, 241, 283, 350 (`RequireAnchorMatch`) and 451-453 (`BackupPath`) need no edit.
  - Leave the `[LoggerMessage]` partials (lines 21-34) as is. Leave the re-index calls at 132 and 186 as is; they now hit the no-op.
  - Do not change logic, encoding detection (`DetectEncoding` around lines 395-410), `WriteAtomicAsync` (lines ~412-445), or the backup naming.
- [ ] 3.4 User-facing messages to resx. In `H/src/Strings.cs` add nothing; in `H/src/Resources/Strings.resx` add one `<data>` per message and replace the literal in PatchEngine with `Strings.Get(...)`/`Strings.Format(...)`. Messages (line numbers in SRC): `File not found: {0}` (64), `Could not read file: {0}` (77), `Unknown operation type: {0}` (87), `Backup failed: {0}` (116), `Write failed: {0}` (126), `OldText must not be empty.` (203), `Anchor not found in {0}: '{1}'` (208, 243), `Occurrence {0} of anchor not found in {1}.` (225), `Anchor must not be empty.` (237), `Pattern must not be empty.` (261), `Invalid regex: {0}` (278), `Pattern not found in {0}: '{1}'` (285), `OldName and NewName must not be empty.` (299), `'{0}' not found in {1}.` (352). Keys: `FileNotFound`, `CouldNotReadFile`, `UnknownOperationType`, `BackupFailed`, `WriteFailed`, `OldTextEmpty`, `AnchorNotFound`, `OccurrenceNotFound`, `AnchorEmpty`, `PatternEmpty`, `InvalidRegex`, `PatternNotFound`, `RenameNamesEmpty`, `IdentifierNotFound`. Keep the text byte-identical so the ported tests that match on message text keep passing. Remove the unit-1 `Placeholder` entry. Check the resx key rule with `resx_check` and `lint_check`. Other ported literals (lines 21-34 log templates) are allowlisted in unit 5, not resx.
- [ ] 3.5 Port `SRCTESTS/PatchEngineTests.cs` to `H/tests/PatchEngineTests.cs`. Changes: usings (drop `AiDevTools.*`, `Microsoft.Extensions.Options` stays), namespace `AiDevHelpers.Helpers.CodeWorkHelper.Tests`, delete the private `NoopReindexer` and use `NoOpFileReindexer`, `new CodeHelperConfig()` to `new CodeWorkOptions()`. Cases (from the source, all verified by name): `ApplyBatch_TwoEditsToOneFile_KeepTwoDistinctBackupsAndTheOriginal`, `Apply_PreservesEncodingAndBom_AndBackupIsByteExact` (Theory), `Apply_LeavesNoTempFilesBehind`, `Apply_RefusesPathsThatEscapeTheWorkspace` (Theory), `Apply_RefusesAnAbsolutePathOutsideTheWorkspace`, `Apply_WithNoWorkspaceRoot_FailsInsteadOfUsingTheWorkingDirectory`, `Rollback_RestoresFromARealBackup`, `Rollback_RefusesASourceThatIsNotABackup`, `Rollback_RefusesATargetOutsideTheWorkspace`. These cover apply, backup, line/encoding preservation and out-of-workspace paths. Some assert on error text from the old `WorkspacePathGuard`; wip's guard messages come from FileEditHelper's resx and may differ: UNVERIFIED, fix the assertion (or use the `Ok == false` check only) if a test fails, and say so in the unit notes.
- [ ] 3.6 Port `SRCTESTS/PatchOperationTests.cs` to `H/tests/PatchOperationTests.cs` with the same edits as 3.5. 11 cases: insert after/before/missing anchor, delete literal/regex/no-match, rename whole identifiers/not found, replace occurrence/not found, dry run.
- [ ] 3.7 Add tests for the gaps the plan names that the source set does not cover (verified absent by the method list): 
  - `Apply_CrlfFile_KeepsCrlfOnUntouchedLines` and `Apply_LfFile_StaysLf` (line-ending). UNVERIFIED how PatchEngine treats `\r\n` (its `CountLines` counts `\n` only; read the apply paths 200-360 while writing and assert what the code actually does, not what is assumed).
  - `Apply_ReplaceOccurrenceBeyondCount_FailsWithOccurrenceNotFound` (out-of-range, `PatchEngine.cs:225`).
  - `Apply_RequireAnchorMatchFalse_...` only if the code path at 206/241/283/350 does something distinct; read before writing, otherwise skip.
  - `Apply_UsesBackupPathOption_RelativeAndRooted` (`BackupRoot`, 451-453): set `BackupPath` to a relative and to an absolute temp folder, assert `BackupPath` in the result lives under it.
  - `Apply_CallsTheReindexerOnce_AndSurvivesItThrowing` using a counting/throwing `IFileReindexer` fake (lines 130-138: exception is caught and logged, the apply still succeeds).
- [ ] 3.8 Confirm no `using` or reference to a `AiDevHelpers` name remains: Grep `AiDevHelpers` and `AiDevTools` under `H/` (expect none, except the `.aidevhelpers/backups` default string).

Verify:
```
dotnet build src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj
dotnet test  src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj --no-build --filter "FullyQualifiedName~PatchEngineTests|FullyQualifiedName~PatchOperationTests"
```
Expect all ported cases plus the new ones pass; report the number from the run, not from the attribute counts. Then `dotnet test` the whole tests project.

---

## Unit 4: Planning and research (model seam, symbol stub, TaskClassifier through the seam)

Commit subject: `Port planner, executor, classifier and research context behind ICodeWorkModel`

- [ ] 4.1 New file `H/src/Model/ICodeWorkModel.cs` (no source file). Content per the approved plan:
  ```csharp
  namespace AiDevHelpers.Helpers.CodeWorkHelper;
  public interface ICodeWorkModel
  {
      string EffectiveModel { get; }
      Task<string?> CallModelAsync(string role, string system, string prompt, CancellationToken ct);
  }
  ```
  Add a `CodeWorkModelRole` static class with `const string Planner = "planner"; const string Draft = "draft";` so call sites do not repeat the literals (a design addition: the approved plan names the two role strings only; UNVERIFIED that the user wants constants, trivial to drop).
- [ ] 4.2 New file `H/src/Model/ModelServerCodeWorkModel.cs`: `public sealed class ModelServerCodeWorkModel(ModelServerClient client) : ICodeWorkModel`. `CallModelAsync`: `string? model = await client.PickModelAsync(ct); if (model is null) return null; return await client.GenerateAsync(model, system, prompt, ct);` (signatures verified in `ModelServerClient.cs` lines 107 and 121; argument order is `(model, system, prompt, ct)`). `EffectiveModel` returns `"HelperModel"` (the source default, `OllamaService.EffectiveModel`, verified). The role maps to no model choice (PickModelAsync has no role input); document that in a comment: roles are carried for a future router that picks per role. `GenerateAsync` throws `HttpRequestException` on an error status: let callers' existing try/catch blocks (PlanBuilder 187-201, TaskClassifier 86-117) handle it.
- [ ] 4.3 New file `H/src/Indexing/ISymbolLookup.cs` and `H/src/Indexing/EmptySymbolLookup.cs` (no source file; shaped from `SymbolSearchService.FindSymbolAsync` as called at `PlanBuilder.cs:140`: `FindSymbolAsync(word, workspaceRoot: root, ct: ct)` returning `IReadOnlyList<SymbolEntry>`):
  ```csharp
  public interface ISymbolLookup
  {
      Task<IReadOnlyList<SymbolEntry>> FindSymbolAsync(string name, string workspaceRoot, CancellationToken ct = default);
  }
  ```
  (Only `FindSymbolAsync`: the dependency method is dropped per user decision, finding 3.) `EmptySymbolLookup` returns `[]`. Comment: index deferred. Also delete the dependency block in PlanBuilder `BuildSymbolContextAsync` lines 146-154 (step 4.9).
- [ ] 4.4 `SRC Planning/PlanStore.cs` (43) to `H/src/Planning/PlanStore.cs`: namespace, drop the Models.Planning using. No logic change.
- [ ] 4.5 `SRC Planning/PlanExecutor.cs` (139) to `H/src/Planning/PlanExecutor.cs`: namespace, drop the three `AiDevTools` usings; `PatchEngine` is now same-namespace. Move the four messages to resx: `Step {0} does not exist in plan {1}.` (49), the AI handoff default (62-64), `Step {0} has no operation and no resolved content was provided.` (86), and `Step not found` (48). Keys `StepNotFoundDescription`, `StepDoesNotExist`, `StepNeedsInput`, `StepHasNoOperation`. Keep text identical.
- [ ] 4.6 `SRC Research/ResearchContextFormat.cs` (31) to `H/src/Research/ResearchContextFormat.cs`: namespace only.
- [ ] 4.7 `SRC Research/ResearchContextService.cs` (384) to `H/src/Research/ResearchContextService.cs`:
  - drop `using AiDevTools.AiDevHelpers.OllamaIntegration.Services;` (line 1); namespace.
  - ctor (lines 56-62): `OllamaService ollama` to `ICodeWorkModel model`; field `_ollama` (line 54) to `_model`.
  - line 210: `string response = await _ollama.CallModelAsync("HelperModel:draft", scorePrompt, ct);` to `string response = await _model.CallModelAsync(CodeWorkModelRole.Draft, "", scorePrompt, ct) ?? "";`. A null reply parses to score 0, summary "" (verified in `ParseScoreResponse`, lines 215-239), so the file is dropped, same as a failed call.
  - Candidate collection (lines 109-147) and `IsExcluded` use fixed exclude lists; no config read (verified: the file takes only the model and logger). Leave unchanged.
  - Prompt text (line 200-208) and section titles in `AppendHeader` etc. are LLM-facing, not UI: allowlist in unit 5.
- [ ] 4.8 `SRC Planning/TaskClassifier.cs` (124) to `H/src/Planning/TaskClassifier.cs` through the seam:
  - drop `using System.Net.Http.Json`, the `CodeHelperConfig` using, and the `HttpClient _http` field and ctor parameter (lines 44-55). New ctor: `(ICodeWorkModel model, IOptions<CodeWorkOptions> config, ILogger<TaskClassifier> logger)`.
  - Replace the body of `ClassifyViaModelAsync` (lines 86-117): build the same prompt string (lines 94-99; keep text identical), call `string? text = (await _model.CallModelAsync(CodeWorkModelRole.Planner, "", prompt, ct))?.Trim() ?? "";` then the unchanged `Enum.TryParse<PlanTaskKind>(text, true, out ...)` returning `(parsed, 0.8)`; keep the `catch (Exception ex)` with `LogTier2ClassificationFailed`; keep the fallback return `(fallback, fallbackConfidence)` (the source's fallback return at lines ~112-117 is UNVERIFIED in detail: read lines 108-117 when porting and keep it).
  - Delete the private `OllamaResponse` class (lines 119-124, with its `SuppressMessage`).
  - The raw `/api/generate` payload used the literal model `"HelperModel"` and `stream = false`; that now lives in the adapter (4.2), which picks a real installed model. Behavior change (accepted by the approved plan): the adapter does not send `HelperModel`. Call it out in the commit body.
  - Tier-1 keyword table (lines 21-41) is code data, not UI text: allowlist in unit 5.
- [ ] 4.9 `SRC Planning/PlanBuilder.cs` (302) to `H/src/Planning/PlanBuilder.cs`:
  - usings: drop the `AiDevTools.*` ones (lines 1-7); keep `Microsoft.Extensions.*` and `System.*`; namespace.
  - fields/ctor (lines 42-66): replace `OllamaService ollama`, `SymbolSearchService symbolSearch`, `DependencyTrackingService dependencies` with `ICodeWorkModel model` and `ISymbolLookup symbols`; keep `TaskClassifier classifier`, `ResearchContextService research`, `IOptions<CodeWorkOptions> config`, `ILogger<PlanBuilder>`. `_dependencies` calls go through `_symbols`.
  - line 140: `_symbolSearch.FindSymbolAsync(word, workspaceRoot: root, ct: ct)` to `_symbols.FindSymbolAsync(word, root, ct)`.
  - lines 146-154: delete the dependency block (`_dependencies.GetFileDependenciesAsync`), per user decision (finding 3).
  - `CallModelAsync` (lines 187-202): `string response = await _model.CallModelAsync(CodeWorkModelRole.Planner, system, prompt, ct); return (response ?? "[]").Trim();` Keep the `catch` returning `"[]"` and `LogPlanModelCallFailed`. Remove the `IPromptAdapter` comment (that adapter is not ported; note in the commit body that the AgentHelpers prompt adaptation is dropped, UNVERIFIED whether anything in wip should replace it).
  - Leave `RawStep.Confidence` as `{ get; } = 0.5` (finding 5).
  - User-facing text to resx: `BuildHandoffPrompt` (lines 279-287), plan summary `{kind} plan: {n} step(s) generated.` (107), `Step {n}` default description (227), `No symbol context available.` (156). Keys `HandoffPrompt` etc. System prompt (166-186) and the `depends on` / `at` lines (143, 152) are LLM context: allowlist.
- [ ] 4.10 Tests (all with a `FakeCodeWorkModel : ICodeWorkModel` in `H/tests/FakeCodeWorkModel.cs` that records `(role, system, prompt)` tuples and returns queued replies, null or throws on demand):
  - `H/tests/TaskClassifierTests.cs`: `HighKeywordScore_SkipsTheModel` (e.g. a prompt with 2+ rename keywords gives confidence >= 0.55, model call count 0); `LowScore_CallsModelWithPlannerRole_AndParsesKind` (fake returns `"BugFix"`, expect `(BugFix, 0.8)` and role `planner`); `ModelReturnsNull_FallsBackToTier1Result`; `ModelThrows_FallsBackToTier1Result`; `ModelReturnsGarbage_FallsBackToTier1Result`; `ThresholdFromOptions_IsHonored` (`ModelCallThreshold = 0` never calls the model). Enum member names used (`BugFix`, `Rename`, `General`, `Research`, `Planning`) are verified from the pattern table; confirm the full `PlanTaskKind` list when porting the model file.
  - `H/tests/PlanBuilderTests.cs`: `ValidJson_BuildsSteps_AndCallsPlannerRole`; `FencedJson_IsUnwrapped`; `MaxPlanSteps_CapsTheSteps`; `AiHelpOperation_RequiresAiHelpAndHasHandoffPrompt`; `ModelThrows_YieldsEmptyPlanWithDefaultConfidence` (steps 0, `OverallConfidence` 0.5, verified at `PlanBuilder.cs:101`); `ModelReturnsNull_YieldsEmptyPlan`; `ResearchKind_PrependsResearchContext` (uses a temp workspace with one `.cs` file and a fake model that answers the draft-role score prompt with `SCORE: 0.9\nSUMMARY: x`, and checks `OriginalPrompt` starts with the research block); `ParsedConfidence_IsAlways05_SoEveryStepNeedsAi` pins finding 5 (name it as a characterization test with a comment pointing to the finding; if the run proves the reverse, delete the test and strike finding 5).
  - `H/tests/PlanExecutorTests.cs`: `MissingStep_ReturnsError`; `AiHelpStep_WithoutContent_ReturnsNeedsAiAndPrompt`; `AiHelpStep_WithResolvedContent_AppliesReplacement` (needs an op, so build the `CodePlan` by hand with `RequiresAIHelp = true` and a `ReplaceOperation`); `Apply_UpdatesStatusInStore_ToCompleted` and `..._Failed`; `ExecutePlan_StopsAtFirstAiHandoffOrFailure`; `ExecutePlan_Cancelled_Throws`. Executor uses a real `PatchEngine` over a temp folder (as the ported patch tests do).
  - `H/tests/PlanStoreTests.cs`: `Save_Get_RoundTrips`; `GetAll_FiltersBySession_NewestFirst` (uses `CreatedAt`, a `CodePlan` property assumed from `OrderByDescending(p => p.CreatedAt)`, verified in PlanStore); `TryUpdate_UnknownId_ReturnsFalse`.
  - `H/tests/ResearchContextServiceTests.cs`: `MissingWorkspace_ReturnsEmpty`; `NoFileScoresAboveMid_ReturnsEmpty`; `HighScoringFile_AppearsInHintBlock` (default format has `WillAskForMissingContext = true`, verified); `EmbedMode_IncludesFileContent` (`WillAskForMissingContext = false`); `ModelReturnsNull_ScoresZero`. Thresholds `HighThreshold`/`MidThreshold` are constants read near line 20-50; read their values when writing assertions: UNVERIFIED here.
  - `H/tests/ModelServerCodeWorkModelTests.cs`: use a copy of the `FakeHandler` pattern (HttpMessageHandler returning canned `/api/tags` and `/api/generate` JSON) and `new ModelServerClient(new HttpClient(handler), new Uri("http://localhost:11434"), TimeProvider.System, TimeSpan.FromSeconds(5))`: `NoModelsInstalled_ReturnsNull`; `PicksModelThenGenerates_PassesSystemAndPrompt`. JSON shape of `/api/tags` and `/api/ps` is read in `ModelServerClient.GetStatusAsync` (lines 29-60): read it when writing the fake: UNVERIFIED here.
- [ ] 4.11 Grep `H/` for `AiDevHelpers`, `AiDevTools`, `Ollama`, `HelperModel` (expect only `EffectiveModel`'s `"HelperModel"` default and the `.aidevhelpers/backups` default).

Verify:
```
dotnet build src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj
dotnet test  src/Helpers/CodeWorkHelper/tests/AiDevHelpers.Helpers.CodeWorkHelper.Tests.csproj --no-build
```
Expect the whole helper tests project green. Report counts from the run.

---

## Unit 5: Verify (solution build, MCP Core baseline, string gate)

Commit subject: `Allowlist CodeWorkHelper non-UI literals and fix scan findings` (only if there is a diff; otherwise no commit and say so)

- [ ] 5.1 Build the affected solution: `dotnet build AiDevHelpers.slnx -c Release` (CI uses MSBuild.exe via vswhere on `windows-latest`, ci.yml lines 36-40; the local `dotnet build` may skip VSIX/.NET Framework projects: if it fails on unrelated projects, build with `ide_build` on the solution or build the helper, FileEditHelper, ModelServerHelper and `src/MCP/Core/tests` projects and say which were skipped).
- [ ] 5.2 Run the MCP Core test suite and compare with the approved baseline of 601: `dotnet test src/MCP/Core/tests/AiDevHelpers.MCP.Core.Tests.csproj` (csproj name verified by review; this worktree ran 601/601 with no filter). Expect 601 passed. Note: the baseline number comes from the approved plan, not re-measured here. If the number differs by exactly the new tests, the new helper is being picked up through a reference and the delta is expected; any failure is a stop.
- [ ] 5.3 String gate. Run `string_scan` (aidevtools) on `src/Helpers/CodeWorkHelper/src`, or run `HardCodedStringTests` directly. For each finding: user-facing text goes to `Resources/Strings.resx` (and the call site uses `Strings`); LLM prompts, the TaskClassifier keyword table, log templates and `IndexStats.ToString` go in `src/MCP/Core/tests/Tools/hardcoded-strings-allowlist.txt` as `CodeWorkHelper|<literal>`, each group preceded by a `#` line with the reason (format verified from the file header: `Helper|literal`, `#` comments). This is the one edit outside `H/` besides slnx/ci/README, and it is allowed because the gate requires it.
- [ ] 5.4 Run `resx_check` and `lint_check` on the new helper (resx duplicate keys, missing keys used in code, editorconfig). Fix findings.
- [ ] 5.5 `SelfTestCoverageTests` (`src/MCP/Core/tests/Tools/SelfTestCoverageTests.cs`): confirm it passes with the new helper present (finding 11). If it fails because the helper is listed but the SelfTest has no `Tools:` match, adjust `H/src/SelfTest.md` wording, not the test.
- [ ] 5.6 Check `git status` for stray `bin/obj` content and that `.gitignore` already covers them (the BookmarkHelper `obj`/`bin` folders exist untracked-but-ignored in the main checkout; UNVERIFIED that `.gitignore` covers the new path, it should by pattern).
- [ ] 5.7 Record gaps in `~/.claude/docs/dogfood.md` (global; the repo rule for a repo-local file is not verified) and add backlog items to `~/.claude/docs/tool-backlog.md` for any aidevtools tool that failed (AiDevHelpers `edit_file` cannot create files, already known). Also log every AiDevHelpers tool used in the tool-use log.

Verify: the three commands above all green; `git diff --stat main..HEAD`-equivalent against `wip` lists only `H/**`, `AiDevHelpers.slnx`, `.github/workflows/ci.yml`, `README.md`, `hardcoded-strings-allowlist.txt`.

---

## Unit 6: Ship (push the branch, merge into wip)

Commit subject (only if a final fix is needed): `Fix <what> found during final verification`. The merge commit subject: `Merge feat/code-work-core (CodeWorkHelper: patch engine, planner, research) into wip`.

- [ ] 6.1 Confirm the worktree is clean and all units are committed. `git log --oneline wip..feat/code-work-core` should show units 1-4 (and 5 if it had changes).
- [ ] 6.2 Push the branch: `git push -u origin claude/code-work-core-db7558` (approved by the global rule: feature branch push). If a submodule exists, push its branch first.
- [ ] 6.3 Merge into `wip`, no PR (global rule: no PR to `wip` unless asked; user chose merge into wip). In the checked-out `wip` at `F:\aidevhelpers\wip`: `git fetch origin`, check `wip` is not behind `origin/wip` (`git rev-list --count wip..origin/wip` must be 0). Then `git merge --no-ff claude/code-work-core-db7558 -F <msgfile>`. Whether a merge into `wip` is within the user's release rule (which names `dev` and `main`, not `wip`) is not stated: the approved plan lists it as the shipping step, so proceed per the plan; UNVERIFIED that `wip` is not protected (a push rejection means stop and report, do not route around it).
- [ ] 6.4 Push `wip`: `git push origin wip`.
- [ ] 6.5 Re-run `dotnet test` for the helper tests project on the merged `wip` (cheap sanity check after merge).
- [ ] 6.6 Clean up: none. The work worktree is the user's own worktree; leave it and the branch in place.
- [ ] 6.7 Report to the peer (the approved plan's "Peer message"): one message with the outcome: branch, merge commit, test counts. Mechanism for reaching the peer is not specified: UNVERIFIED (ask the user if no channel is known; do not guess).

Verify: `git log -1 wip` shows the merge; `git status -sb` shows `wip` equal to `origin/wip`.

---

## Final report contents (for the user, after unit 6)

Ported files (list), stubs (`NoOpFileReindexer`, `EmptySymbolLookup` including the dependency method), measured test counts for the helper project and MCP Core vs 601, deviations (findings 1, 2, 3, 4, 5, 6, 9), open choices (BackupPath default, role constants, dropped prompt adapter, commit trailer), and what the next slice needs (CodeWork and Calibration MCP tools, CapabilityAssessor, WorkflowSessionStore, CalibrationService, the real index behind the stubs, and the `RawStep.Confidence` fix).
