# ExtensionsHelper self test

Tools: `ExtensionList`, `ExtensionInfo`, `ExtensionAddPlan`, `ExtensionAddConfirm`, `ExtensionWorkspaceSetup`, `BuildEnv`.

## Full self test

Fixture: a scratch folder with a `.sln`, and a folder for `.vscode`.

- `ExtensionList` (ide = VsCode): PASS when `ok` is true and `items` is a list.
- `ExtensionInfo` (ide = VsCode, id = an installed id): PASS when `ok` is true.
- `ExtensionInfo` (ide = VisualStudio, id = a known Marketplace id): PASS when `ok` is true. Needs network. Record NOT RUN when offline.
- `ExtensionAddPlan` (ide = VsCode, id = an id that is not installed): PASS when `ok` is true and a `token` is returned. Nothing installs.
- `ExtensionAddConfirm` (token from the plan): PASS when the reply holds the exit code and output. This installs the extension, so run it only with the operator's approval.
- `ExtensionAddConfirm` (same token again): PASS when `ok` is false.
- `ExtensionAddPlan` (ide = VisualStudio, id = the full path of a test `.vsix`) then `ExtensionAddConfirm`: PASS when `ok` is true and `pending` is true. It installs into the real Visual Studio, so run it only with the operator's approval and uninstall afterwards. With no Visual Studio running it starts one.
- `ExtensionWorkspaceSetup` (folderPath = fixture, solutionPath = fixture): PASS when `.vscode/extensions.json` lists the C# extensions and existing keys are kept.

Record each as PASS, FAIL or NOT RUN with the exact arguments and reply.

## BuildEnv

- `BuildEnv`: PASS when `ok` is true and `installs` lists each Visual Studio install with `msBuildPath` and `vsSdkTargetsPath` (null where the extension development workload is missing). PASS with `ok` false only when `error` says vswhere was not found.
