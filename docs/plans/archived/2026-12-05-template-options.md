# Template options and workload gating: plan, 2026-12-05

Status (2026-12-06): DONE. Units 0 to 9 merged to wip (2026-12-05). Decisions made by the user; Sonnet review run 2026-12-05, findings folded in below.

Done notes: Unit 6 plans the workload install in `ProjectAdder`/`ProjectTools`; ProjectAdder refuses confirm while a workload is missing and restores the token. A template that is not listed but whose workload is missing returns no add token; the user installs, then plans again. Unit 6 orchestration in ProjectTools has no test harness (MCP Core). Unit 8 is `TemplateSourceInstall` with its own yes.

## Goal

1. Callers pass template options (for example Blazor Web App: `interactivity`, `auth`, `all-interactive`) to `project_add_plan`.
2. Templates whose workload is not installed are detected. `project_types_list` and `project_add_plan` report them, and the plan offers the workload install in the same flow.
3. A template that is neither installed nor workload-provided asks the user what to do (see Unknown template).

## Decisions (from the user)

- Template options: a generic `templateOptions` map of name/value pairs. Each name and value is validated against the parsed output of `dotnet new <short> --help` for the requested language, before `dotnet new` runs. No per-template code.
- Missing workload: the plan includes an elevated workload install step. Confirm runs the install first, then creates the project. The install uses the existing `WorkloadInstallService` / `IElevInstaller` path and the workload table `InstallableWorkloads`. No new install surface.

## Layering (review finding 1)

`ProjectAdder` lives in `Helpers/ProjectHelper` and cannot reference `MCP/Core`. `WorkloadInstallService` lives in `MCP/Core`. So the orchestration lives in `ProjectTools` (MCP/Core):

- `project_add_plan` asks `ProjectAdder` for the add plan, and if workloads are missing asks `WorkloadInstallService.Plan` for a workload plan. It returns both tokens.
- `project_add_confirm` runs the workload confirm first, then `ProjectAdder.ConfirmAsync`. A test proves the add confirm refuses when the workload token was not confirmed.

## Approval (review finding 2)

`project_add_plan` shows the workload command and the admin note. The workload install needs its own yes (plan then confirm, as `WorkloadInstallService` already does). The add confirm does not carry the install approval. A failed build after a successful install does not roll the install back; the plan says so. The "nothing written" claim covers only a failed install.

## Installable table (review finding 3)

`InstallableWorkloads` offers maui, android, ios, wasm-tools. A template whose missing workload is not in that table (for example `maui-windows`, `wasm-tools-net10`) gets a plan error that names the workload, not a token. Adding one means a table change and a pin update (the pin rule in CLAUDE.md).

Verify the template mapping before Unit 4. `WorkloadCheck` maps `blazorwasm` to `wasm-tools`, but the plan's own note says Blazor WebAssembly needs it only for AOT publish. Decide whether the mapping stays, and record it.

## Verified against code

- `ProjectAdder` runs `dotnet new <template> -n -o --language -f <framework>` with no template options (`ProjectAdder.cs:108`).
- `WorkloadCheck.ForProjectType` (`WorkloadParsers.cs:126`) is a hardcoded table. Only the `WorkloadCheck` tool uses it, not the add path.
- `dotnet new blazor --help` prints each option with its type, choices and default.
- `ProjectTypesList` runs only `dotnet new list` (`ProjectTools.cs:34-39`). A template that is not listed can never appear there, so `needsUserChoice` for an unlisted name is produced by `project_add_plan` only.
- Local SDK is 11.0.100. Installed workloads: android, ios, maccatalyst, macos, maui, maui-windows, wasm-tools, wasm-tools-net10.

## Units (each: failing test first, then implementation, per `tdd`)

0. **Layering and result shape.** `AddPlanResult` gains `NeedsUserChoice`, `TemplateName`, and the workload plan/token fields. `ProjectAddPlan` JSON exposes them. Test the JSON shape.
1. **Help parser.** `TemplateOptionParser` in `src/Helpers/ProjectHelper/src` parses `dotnet new <short> --help` into option records: name, short alias, kind (bool, choice, text), choices, default. Parse with the requested language. Tests use saved fixtures: `dotnet new blazor --help` for C#, and one for F# or VB if a template there differs.
2. **Option validation.** `TemplateOptions.Validate(parsed, requested, reserved)` returns the argument list or errors. Refuse unknown names, bad choices, bad bools, and any name or value beginning with `-`. Refuse names that collide with the add tool's own arguments: `-n`, `-o`, `--language`, `-f`, `framework`.
3. **Wire into the add path.** `AddRequest` gains `TemplateOptions`. `ProjectAdder.PlanAsync` validates them and records the argument list in `Pending`. `ConfirmAsync` rebuilds the plan, compares the argument list as part of the drift check, and passes the arguments to `dotnet new`. Tests use the recording seam; one `dotnet new <short> --help` call per plan and per confirm.
4. **Template source resolution (was 4b).** `TemplateSource` returns `Installed | WorkloadProvided(workloads) | Unknown`. Tests cover all three from saved `dotnet new list` fixtures, including one with the template absent and its workload missing.
5. **Workload detection (was 4).** Replace the hardcoded `WorkloadCheck.ForProjectType` lookup with a check against `dotnet workload list` and the template's required workloads. `project_types_list` adds `available` and `missingWorkloads` per template. Unlisted-but-workload-provided templates are reported as WorkloadProvided, not Unknown.
6. **Install in the same flow.** `ProjectTools` orchestrates the workload plan and confirm described in Layering and Approval. Tests: add confirm refuses without a confirmed workload token; a failed install writes nothing; a failed build after install reports that the install stays.
7. **Unknown template.** `needsUserChoice: true` with the template name, and the assistant asks one question with three choices: search for an extension, give a source, or correct the request. Nothing is installed or written until the user picks.
8. **Source install (choices 1 and 2).** A new plan/confirm pair for `dotnet new install`. The plan shows the exact source (NuGet package id, local folder or git URL), validates its form, and needs its own yes. Template packages can run post-actions, so the plan says so. Tests cover validation and the drift check; no live install in tests.
9. **Docs and self-test.** `Strings.resx`, `mcp-tools.md`, `SelfTest.md`, `docs/features.md`, `CHANGELOG.md`, and the `ProjectAddPlan`, `ProjectTypesList` tool descriptions.

## Open risks

- `dotnet new list` may omit templates whose workload is missing. Detection must not depend on the template being listed (Unit 5 test covers this).
- The elevated install runs inside an add flow. Its tests must hold under the pin rule in CLAUDE.md.
- `dotnet new install` template post-actions can run code. Unit 8 must show the exact source before confirm.

## Decisions recorded 2026-12-05

- Keep the `blazorwasm` → `wasm-tools` mapping.
- Keep the separate yes for the workload install inside an add.
