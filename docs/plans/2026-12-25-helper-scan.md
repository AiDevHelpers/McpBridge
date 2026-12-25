# Helper and extension-member candidates (scan, no code changed)

Status as of 2026-12-25 (wip defdf917). The ranked list below is the original scan and is partly out of date.

- Unit 1 (text helpers): done, `TextLimit` in Common.
- Unit 2 (process runners): done. Most listed runners already used `CommandRunner`; only the OpenSolution runner moved. The LogHelper runner is kept because its contract differs.
- Unit 3 (SHA-256): partly done. `Sha256Hex` is in Common; 29 direct calls remain outside tests.
- Unit 4 (quoting): closed with no change. The "probable bug" below was wrong: the PowerShell escaping is correct and `TerminalTypes.Quote` only quotes fixed executable paths.
- Unit 5 (shared test stand-ins): not started.
- Added later: update the IdeHelpers and AgentHelpers submodule pins (not done).

Scope: McpBridge (wip), AiDevHelpers.IdeHelpers (wip), AiDevHelpers.ProcessHelpers (wip), AgentHelpers (main), SimpleModelServer (main). Found by grep over method names, duplicated bodies and call sites, plus reading the bodies of the matches. Not a line-by-line read of every file. Paths are relative to each repo root.

## Ranked candidates

1. **Tail/truncate text helpers (10 private copies in McpBridge, plus 3 Truncate variants).** `MCP/Core/src/IdeTestRunService.cs:182`, `GateTools.cs:86`, `ScriptRunService.cs:217`, `ToolInstallService.cs:106`, `Services/WorkloadInstallService.cs:66`, `ScriptHelper/src/ProcessVisibleRunner.cs:72`, `Helpers/TestingHelper/src/CoverageService.cs:88`, `Helpers/ProjectHelper/src/ProjectFixer.cs:371`, `TemplateSourceInstall.cs:122`, `ProjectAdder.cs:394`. Truncate: `MCP/Core/src/Instructions/DocMetadataExtractor.cs:76`, `Helpers/FileEditHelper/src/FileEditEngine.cs:386`, `Helpers/CodeWorkHelper/src/Patching/PatchEngine.cs:481`. Limits differ (2000, 4000, a constant) and one adds a marker. **Move to:** Common, one `TextLimit.Tail(text, max, marker)` / `Truncate`. Low risk, mechanical.

2. **Process runners (about 8 private runner classes, 30+ raw `Process.Start` sites).** `MCP/Core/src/GateTools.cs:92` (GateProcessRunner), `MCP/Core/src/LintTools.cs:81`, `Helpers/ExtensionsHelper/src/ICommandRunner.cs:12`, `Helpers/PackageHelper/src/EcosystemOutdated.cs:13`, `Helpers/TestingHelper/src/CoverageService.cs:15`, `ScriptHelper/src/RequestHandler.cs:34`, `Helpers/LogHelper/src/Sources/ProcessRunner.cs:8`. Raw Process.Start: `Tray/Tray/src/*` (about 9 files), `MCP/Core/src/DevenvLauncher.cs`, `IdeInstanceLifecycle.cs`, `IDELauncherService.cs`, `LaunchingSolutionBackends.cs`, `TestingTools.cs`, `ElevatedLaunch.cs`, `ScriptHelper/src/ProcessScriptRunner.cs`, `BrokerSession.cs`. **Move to:** the existing `AiDevHelpers.ProcessHelpers` `CommandRunner`/`CommandLine` (already a submodule that Common references). Medium effort; biggest payoff, but each site has its own timeout and output rules, so keep behavior tests with each move.

3. **SHA-256 hex hashing (about 45 call sites, about 12 private wrappers).** Existing: `ScriptHelper/src/Fingerprint.cs:11` (Sha256Hex), `Tray/Tray/src/SimpleModelServerDownloader.cs:116`, `Common/src/RepoSettingsFile.cs:191`, `Helpers/ExtensionsHelper/src/ExtensionsService.cs:199`, `Helpers/LocalizationHelper/src/PseudoWriter.cs:82`, `MCP/Core/src/Instructions/InstructionOptimizerService.cs:437`, `ContextClean/Stages/03_CodeBlockCollapsingStage.cs:103`, `01_DeduplicationStage.cs:193`. IdeHelpers: `Engines/PlanHash.cs:38`, `tests/.../CustomBackendVerifierTests.cs:20`. **Move to:** Common `Hashing.Sha256Hex(string | byte[] | path)`. Caution: output formats differ (hex vs Base64 vs Base64url in `Tray/MCP.Http/src/AuthCodeStore.cs:105`, `MCP/Shim/src/ShimAuth.cs:26`), so keep each format explicit. Do not unify token hashes into one helper without a test for each.

4. **Argument quoting, with a probable bug.** `MCP/Core/src/ElevatedLaunch.cs:56` escapes embedded quotes. `MCP/Core/src/InteractiveScriptRunner.cs:45` and `Common/src/Terminals/TerminalTypes.cs:217` do not, and TerminalTypes wraps the raw path in quotes with no escaping. `ScriptHelper/src/WindowsArguments.cs:9` already has a Quote. **Move to:** `WindowsArguments.Quote`, and check whether TerminalTypes needs the escaping fix. Treat it as a bug fix, not only a move.

5. **Test doubles repeated across test projects.**
   - Identity `Protect`/`Unprotect` stub in 6 Shim/Http test files (`Tray/MCP.Http/tests/ClientTokenStoreTests.cs:156`, `MCP/Shim/tests/RogueShimClientTests.cs:48`, `MultiShimTests.cs:72`, `ShimRecoveryTests.cs:32`, `ShimAuthTests.cs:72`, `PathChangeTests.cs:28`).
   - `TextOfAsync` in 7 `Installers/Vs2026/Core/tests` files.
   - `IGitRunner` fakes in about 8 `Helpers/SourceControlHelper/tests` files.
   - `WaitFor`/`Hold` in tray tests; `Quote` in 4 RoslynHelper tests.
   **Move to:** one test-support project per area. Low risk.

6. **Localization wrapper.** `Strings.Format` and `Get` are copied in about 27 files across McpBridge, IdeHelpers and SimpleModelServer. Each copy uses its own resx, so only the 2-line body is shared. **Move to:** a generic base in Common (or a source generator). Low value per file, cheap to do.

7. **Result factories.** `Refused(...)` and `Fail(...)` private factories in about 15 classes (for example `Helpers/PackageHelper/src/PackageApplyService.cs:71`, `ScriptHelper/src/SecretUseService.cs:44`, `IdeHelpers/.../SolutionCreator.cs:100`). Each returns a different result type. **Option:** a shared `Result<T>` in Common. Ergonomics only; medium churn.

8. **AgentHelpers context formatters.** `AgentHelpers/src/AiDevHelpers.AgentHelpers.{Anthropic,Qwen,DeepSeek,OpenSource}/…ContextFormatter.cs` each have a `Format` method. I read the Anthropic one: it builds the same sections (summary, requested files, dynamic suffix) with variant-specific preprocessing. **Move to:** a shared section builder in `AgentHelpers.Core`. Medium effort. I read only one of the four.

9. **JsonSerializerOptions.** 14 `new JsonSerializerOptions` in McpBridge. **Option:** shared instances where the settings match. Check settings first; I did not compare them.

10. **Path helpers.** `PathFor(...)` in about 10 classes (state files under `.aidevhelpers` and similar). Low value; mention only.

## Not covered or checked only by grep

- SimpleModelServer: 7 Process.Start sites (Server `Program.cs`, `SimpleModelPairApp.cs`, Config `GpuDetector.cs`, UI `GoldenSetRunner.cs`, Ollama `OllamaProcessManager.cs`, Evals `GitInfo.cs`). Candidate for one process helper, but I did not read the bodies.
- AgentHelpers beyond the formatters, and AiDevHelpers.ProcessHelpers itself.
- 293 `Dispose` matches in McpBridge were not reviewed; most are probably IDisposable boilerplate.
- `RunAsync` (about 100 matches) was not reviewed.
- Submodule copies in `external/` were not compared with the in-tree copies in `src/Helpers`.

## Repo state at scan time

- McpBridge checked out `wip` (fetched from origin; local clone had only `main`). Its `.gitmodules` points `external/IdeHelpers`, `external/AgentHelpers`, `external/ProcessHelpers` at the three helper repos.
- AiDevHelpers.IdeHelpers and AiDevHelpers.ProcessHelpers: `wip`.
- AgentHelpers and SimpleModelServer: `main` (did not check for a `wip` branch).
- No code was changed and nothing was committed.
