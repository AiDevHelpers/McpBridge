# Lite gate

Run before each commit. It is the fast check; the full gate in `full-gate.md` still runs before a PR to `dev` or `main`.

The steps use the `mcp__AiDevHelpers__` tools, so they run in an open Visual Studio instance on the solution. The
machine block below is what `gate_plan` and `gate_run` read in `lite` mode; the prose is the same gate by hand.

## Steps

1. **Find the instance.** Call `mcp__AiDevHelpers__ide_list_instances`. If no instance has `AiDevHelpers.slnx` open, call
   `mcp__AiDevHelpers__ide_open_solution` with the full path of `AiDevHelpers.slnx`, then list again. Stop only if the solution is still not open after that open call; if it is not open, open it rather than asking.
2. **Changed files and affected tests.** Call `mcp__AiDevHelpers__git_status` with the repo folder, then
   `mcp__AiDevHelpers__test_affected` with the repo root (it reads the changed files from git). Note the test projects it lists.
3. **Lint and resources.** Call `mcp__AiDevHelpers__lint_check` with the repo root. Stop on any `error` finding; duplicate resx keys
   are among them. Run each resource check only when its condition holds, all in parallel:
   - `resx_check`: a `Strings.resx` changed, or a changed `.cs` file adds a `Strings.Get` or `Strings.Format` call. Call it once
     with the repo root, so keys used from another project count as used. Stop on `missing`; report an `unused` key only if this change caused it.
   - `string_scan`: a changed `.cs` file outside a `tests` folder adds a string literal. Call it on that file and look only at the added
     lines. Move new user-facing text to a `Strings.resx`.
   - `localization_sync_check`: a changed project has a `Strings.<culture>.resx`. Call it with that project's folder. Stop on `missing`
     or `placeholder-mismatch`; report `untranslated` without blocking. The repo has no culture files today, so this is skipped.
   Then call `mcp__AiDevHelpers__project_audit` with `root` set to the repo root. Stop on any finding with `severity` `error`
   (framework, property, analyzer, test SDK); `info` and `warning` findings are reported, not blocking.
4. **Build only the changed and affected projects.** Build each project with a changed file and each test project step 2 listed,
   one at a time: `dotnet build <project.csproj> -m:1`. If no project changed, skip this step. Stop if a build fails.
   For `src/Installers/Vs2026/Installer` use Visual Studio's Framework MSBuild, because `dotnet build` fails on it (MSB4018):
   `"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" <project.csproj> -restore`.
   Never build `AiDevHelpers.slnx` here: that is the full gate's job. The `build` tool builds only the whole solution, so do not use it.
5. **Test only the affected projects.** If step 2 listed no test project, skip this step. Otherwise call `run_tests` once for each
   project step 2 listed, one at a time, with `solutionPath` set to `AiDevHelpers.slnx` and `project` set to that project.
   Never call it without `project`: that runs the whole solution, which is the full gate's job. Stop if any test failed.
6. **TypeScript, only when a `.ts` file or a `package.json` changed.** There is no aidevtools step for npm, so run the
   same npm commands as the full gate for the two projects, in a terminal:
   - `npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core run lint` and `... run test`
   - `npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode run build`, `... run lint` and `... run test`
7. **Plugin submodules, only when `external/Plugins*` or `scripts/gate-plugins.ps1` changed.** Run `pwsh -NoProfile -File scripts/gate-plugins.ps1`. It fails on a dirty plugin submodule or one built against a different `external/Plugins` commit than McpBridge pins, then builds each with `dotnet`.

## Machine block

`GatePlanner` reads this block (the `lite` fence) to plan the lite steps. Each line is one step: an optional
`if changed <globs>:` condition, then a `tool:` call, a `foreach` over changed items, or a command. `# covers:` above a command
names the verb and path it builds or tests. Keep it in step with the prose above.

```lite
if changed *.resx,*.cs: tool: resx_check root={root}
tool: lint_check root={root}
if changed *.cs: foreach file include=*.cs exclude=**/tests/** tool: string_scan path={file}
foreach project has=Strings.*.resx tool: localization_sync_check root={projectdir}
tool: project_audit root={root}
foreach project path=src/Installers/Vs2026/Installer {msbuild} -restore -m:1 -p:Configuration=Debug {project}
foreach test-project path=src/Installers/Vs2026/Installer {msbuild} -restore -m:1 -p:Configuration=Debug {project}
foreach test-project path=src/Installers/Vs2026/Installer dotnet test -c Debug --no-build --filter Category!=Tpm {project}
foreach project dotnet build -c Debug -m:1 -p:SkipNpm=true {project}
foreach test-project dotnet test -c Debug --filter Category!=Tpm {project}
if changed *.ts,*.js,*.mjs,tsconfig*.json,package.json: npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core run build
if changed *.ts,*.js,*.mjs,tsconfig*.json,package.json: npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core run lint
if changed *.ts,*.js,*.mjs,tsconfig*.json,package.json: npm --prefix src/Installers/VsCode/Core/AiDevTools.VsCode.Core run test
if changed *.ts,*.js,*.mjs,tsconfig*.json,package.json: npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode run build
if changed *.ts,*.js,*.mjs,tsconfig*.json,package.json: npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode run lint
if changed *.ts,*.js,*.mjs,tsconfig*.json,package.json: npm --prefix src/Installers/VsCode/Installer/AiDevTools.VsCode run test
if changed external/Plugins,external/Plugins/**,external/Plugins.*,external/Plugins.*/**,scripts/gate-plugins.ps1: pwsh -NoProfile -File scripts/gate-plugins.ps1
```

## Not in the lite gate

`dotnet format --verify-no-changes`, `dotnet list package --outdated`, the whole-solution build and test run, and the Release-configuration build. The full gate runs them.
