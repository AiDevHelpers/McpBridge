# Full gate

Run before a PR to `dev` or `main`. One command per line in the `gate` block; a line that starts with `!` is advisory
(it may fail without stopping the gate). The gate stops at the first failing step.

Close running `AiDevHelpers.MCP` processes yourself first: they lock the server's output files. The build step refuses to run while one is up and lists its pid; it never stops a process.

The `gate-tpm.ps1` step runs the `Category=Tpm` tests elevated and shows a UAC prompt; someone must be at the machine to approve it.

```gate
# covers: build AiDevHelpers.slnx
pwsh -NoProfile -File scripts/gate-build.ps1
pwsh -NoProfile -File scripts/gate-plugins.ps1
pwsh -NoProfile -File scripts/normalize-eol.ps1
dotnet format AiDevHelpers.slnx --verify-no-changes --no-restore
dotnet test AiDevHelpers.slnx -c Release --no-build --filter "Category!=Tpm"
dotnet test external/Plugins/AiDevHelpers.Plugins.slnx -c Release
pwsh -NoProfile -File scripts/gate-coverage.ps1
pwsh -NoProfile -File scripts/gate-perf.ps1
pwsh -NoProfile -File scripts/gate-tpm.ps1
npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core ci
npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core run lint
npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core test
npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode ci
npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode run build
npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode run lint
npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode test
```

## Steps through aidevtools

The `gate` block above is what `gate_run` runs, except that it replaces the advisory outdated line with package updates. The same gate through the aidevtools MCP tools, in an open Visual Studio
instance on the solution, is below. Stop at the first failing step. Close the running `AiDevHelpers.MCP` servers yourself first.

1. **Instance.** `mcp__aidevhelpers__ide_list_instances`; if `AiDevHelpers.slnx` is not open, `mcp__aidevhelpers__ide_open_solution`.
2. **Release build.** `mcp__aidevhelpers__ide_set_configuration` with `Release`, then `mcp__aidevhelpers__ide_build`. On failure,
   `mcp__aidevhelpers__ide_get_build_diagnostics` with severity `error`.
3. **Warnings.** `mcp__aidevhelpers__ide_get_build_diagnostics` with severity `warning`. Any warning fails the gate.
4. **Tests, in the mode the repo uses.** Pick the run by the IDE the solution is open in and the `IdeTestRunMode` setting:
   - Visual Studio, `TestExplorer` (the default): `mcp__aidevhelpers__ide_run_tests` with `solutionPath` set to `AiDevHelpers.slnx` and no `project`, then `mcp__aidevhelpers__ide_get_test_results`.
   - Visual Studio, `DotnetTest`, or no IDE: the same call runs `dotnet test` with a TRX file; read it with `mcp__aidevhelpers__ide_get_test_results` in `DotnetTest` mode.
   - VS Code: `mcp__aidevhelpers__ide_run_tests` with `ide` set to `VsCode`, not a raw `dotnet test`.
   Do not pass `project` for the gate. Any failure fails the gate.
   Test Explorer ignores the `.runsettings` filter, so it shows the key-creation Tpm test as skipped when not elevated.
   Run `scripts/gate-tpm.ps1` as well: only the tests that need administrator rights are elevated.
5. **Format, outdated packages, npm.** No aidevtools tool covers these. Run the matching lines from the `gate` block:
   `dotnet format ... --verify-no-changes`, `dotnet list ... package --outdated` (advisory), and the npm lines for both TypeScript projects.
