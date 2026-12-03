# Dogfood notes

Read when running Tpm tests, tests through Test Explorer, or installing an extension. `CLAUDE.md` points here.

## Tpm tests

They need administrator rights and a TPM. Run them in an elevated `terminal_session` (`action: open`, `elevated: true`):
`dotnet test src/ScriptHelper/tests/AiDevHelpers.ScriptHelper.Core.Tests.csproj -c Release --filter "Category=Tpm" -p:RunSettingsFilePath=`.
`dotnet test` excludes them through `.runsettings`. Test Explorer ignores that filter and shows the key-creation test as skipped when not
elevated. The full gate runs them through `scripts/gate-tpm.ps1`, so only the tests that need it are elevated.

## Test Explorer

Default test path. `ide_run_tests`, then `ide_get_test_results` (reads the Tests pane: counts, failing names, `failure_details`).
`ide_get_test_summary` gives the same counts. The `DotnetTest` mode and its TRX file are optional.

## Installing an extension

Use `scripts/update-vs-extension.ps1` and exactly one installer run, with every VS closed. Never start `VsixInstaller` per instance: its one
dialog lists each VS 18 instance, tick all. Community and Insiders both load the extension, so check both. Pin the bridge's
`System.Text.Json` to the version VS ships: a newer one stops `BridgePackage` loading (see the csproj comment).
