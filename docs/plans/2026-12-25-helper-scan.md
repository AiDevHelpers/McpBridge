# Helper and extension-member candidates

Status as of 2026-12-25, checked against `wip` at defdf917. Paths are under `src/`.

## Summary

| # | Item | State |
|---|------|-------|
| 1 | Tail and truncate text helpers | Done |
| 2 | Process runners onto `CommandRunner` | Done |
| 3 | Shared SHA-256 hex helper | Partly done |
| 4 | Argument quoting | Closed, no change needed |
| 5 | Shared test stand-ins | Not started |
| - | Update the IdeHelpers and AgentHelpers submodule pins | Not done |
| - | Settings JSON helper (added during the work) | Done, read side open |

## Done

1. **Text helpers.** `Common/src/TextLimit.cs` holds `Tail` and `Truncate`. The old private methods are now one-line calls to it. Left alone: `PatchEngine.Truncate` (CodeWorkHelper does not reference Common), `DocMetadataExtractor.Truncate` and `CoverageService.Tail` (different logic).
2. **Process runners.** Most of the runner classes already used `CommandRunner`. The original scan was wrong to call them duplicates. Only the OpenSolution runner moved. `Helpers/LogHelper/src/Sources/ProcessRunner.cs` is kept because it throws on a non-zero exit.
- **Settings JSON.** `Common/src/JsonObjectFile.cs` is used by GlobalEdition, RepoOverrides, ElevationFiles, RepoRules and ConfigHelper's SettingsWriter. ConfigHelper now references Common.

## Closed

4. **Argument quoting.** The original scan called `TerminalTypes.Quote` a probable bug. That was wrong. It only quotes fixed executable paths, which cannot contain a quote mark. `InteractiveScriptRunner` uses correct PowerShell single-quote escaping.

## Remaining

### 3. SHA-256 hex

`Common/src/Sha256Hex.cs` has `OfText` only (upper case). Three call sites use it: InstallableWorkloads, RepoSettingsFile and ClientConnectWire. 28 other lines outside tests still call `Convert.ToHexString(SHA256...)` or `ToHexStringLower`:

- CodeIndexHelper: CodeIndex (2), IndexLocator (2), LocalModelTriage
- Data/Core: SemanticIndexService
- ExtensionsHelper: ExtensionsService
- LocalizationHelper: CultureSyncWriter, PseudoWriter, StringExtractor, TranslationService
- ProjectHelper: ProjectAdder, ProjectFixer, TemplateSourceInstall
- MCP/Core: InstructionOptimizerService, PlanTools, ScriptRunTracker, ServerControlRuntime
- MCP/Shim: ShimAuth, ShimLog
- ScriptHelper: ExecutablePinner, Fingerprint, SecretManifest, SecretPrompt, SecretVault
- Tray: SimpleModelServerDownloader
- Updates: UpdateManifestWriter, UpdateReplayRecord

Several need byte or stream overloads, lower case or truncation, and some projects may need a reference to Common. Keep every output format as it is. Leave the Base64 and Base64url hashes (ClientTokenStore, AuthCodeStore, ShimAuth.Challenge) alone.

### 5. Test stand-ins

The counts are higher than in the original scan.

- `TextOfAsync`: 23 files in `Installers/Vs2026/Core/tests`.
- `IGitRunner` fakes: about 33 classes, mostly in `Helpers/SourceControlHelper/tests`.
- Identity `Protect` stubs: 12 files (5 in MCP/Shim tests, 6 in ScriptHelper tests, 1 in Tray/MCP.Http tests). Check they implement the same interface before sharing.
- `Quote(string value)`: 7 files in `Helpers/RoslynHelper/tests`.

### Submodule pins

IdeHelpers is pinned at 6b21320b and AgentHelpers at 22cd81a4, both behind their repositories.

### Also open

- Read-side parsing in ElevationFiles and RepoRules. Error handling differs, so it was not merged.

## Lower value, not approved as units

- `Strings.Format` wrapper: copied in 25 files under `src/`.
- `Refused` and `Fail` result factories: 25 private methods.
- `new JsonSerializerOptions`: 14 lines.
- `PathFor` helpers: 13 matches.

Not rechecked since the 2026-12-24 scan: the AgentHelpers context formatters (only the Anthropic one was read) and the Process.Start sites in SimpleModelServer.

## Verification

- After units 1 and 2 (4fc1d58a), on Windows: solution build with 0 errors, Common 133/133, ConfigHelper 51/51, ScriptHelper core 726 passed and 1 skipped.
- SHA-256 commits: no Windows result reported. On Linux the 2 `Sha256Hex` tests pass. The full Common project had 125 passed and 11 failed, in tests that appear to need Windows.
- The aidevtools lint, resx and string checks have not been run on this work.
