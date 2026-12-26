# Route all elevation through one broker to cut UAC prompts
State: draft
Change: Review: original unit 1 could not go red. User chose broker lifetime = whole logon session.
Change: Review findings folded in; user decisions: installers/tools UAC unless a signed repo setting says otherwise; approvals and registration keep UAC; secrets ask first; VS open gated by a signed repo setting in the repo (unset = ask); broker stays up for the logon session.

## Units

### Unit 1: Cross-process broker start gate and failure paths
Status: pending

Existing BrokerSessionTests already cover answering-broker, reuse and concurrent calls in one instance; do not re-test those. Gaps to test first: (a) two BrokerSession instances in separate processes (tray and scripthelper.exe) must not both raise UAC: machine- or user-wide start lock plus shared decline cooldown; (b) a missing broker exe returns a cannot-start result, not a thrown Win32Exception; (c) a broker install with no mode file is detected before the UAC prompt. Make Broker.EnsureAsync and the tray ForInstall share one instance per process. Files: src/ScriptHelper/src/BrokerSession.cs, src/ScriptHelper/client/Broker.cs, src/Tray/Tray/src/TrayApp.cs, tests. Done when: new tests red before, green after. Broker stays up for the whole logon session: remove the 30-minute idle exit for that mode and test it.

### Unit 2: Brokered reinstall and install-type scripts only
Status: pending

Stays on direct UAC: secrets (ElevatedSecretsHelper; asked each time whether to use elevation), SMS installer (SimpleModelServerDownloader; revisit only when built locally under the signed-setting rule of unit 5), stop-broker.ps1 (deadlocks inside the broker), approval and registration steps (unit 3), install and uninstall (Repair/Install UAC unless a signed repo setting says otherwise). Brokered: service-reinstall.ps1. Work: add service-reinstall.ps1 to installer/package.elevated.json and the manifest in build-package.ps1, pin it, approve it in script-helper-install.ps1. Stage its sibling scripts with it (its & (Join-Path $PSScriptRoot ...) calls are invisible to DependencyScanner). Failing test first: a staged run finds its siblings. Raise the broker RunTimeout for install and reinstall scripts, with a test. Files: src/Tray/Tray/src/UacScriptRunner.cs, src/ScriptHelper/src/RequestHandler.cs, scripts/service-reinstall.ps1, installer/package.elevated.json, build-package.ps1. Done when: tests green and a live reinstall reports its result after the tray restarts.

### Unit 3: Batch setup steps into one elevated run
Status: pending

Setup steps (register, approve, approve-all, allow-script, allow-folder, allow-all, tools) keep their own UAC: they authorize the broker, so the broker must not run them. Cut prompts by batching: RunFlow runs its register and allow or approve steps in one elevated invocation, one UAC total. Failing test first: a RunFlow with register plus allow issues one elevation, not two. Move the decision logic into src/Common or Core behind a seam (the client exe has no test project). Keep --approved-in-chat rules. If no broker exists, detect that before any prompt so the fallback never prompts twice. Files: src/ScriptHelper/src/RunFlow.cs, src/ScriptHelper/client/ElevatedSetup.cs, Program.cs, Core tests. Done when: tests green and one UAC per setup run.

### Unit 4: VS elevated open through the broker, gated by a signed repo setting
Status: pending

Reuse the existing open kind (OpenKind, scripthelper open, DevenvSolutionLauncher.TryBrokerLaunchAsync). Callers to update: src/MCP/Core/src/DevenvLauncher.cs:135, IdeInstanceLifecycle.cs:79, IdeSolutionOpener. Decision (user): a signed repo setting, stored in the repo itself (not the main install file), decides whether VS opens elevated without a prompt. If unset, ask the person. Failing tests first: (a) the broker's open refuses when the signed repo setting is not on (RequestHandler.Open); (b) scripthelper open calls EnsureAsync, so a down broker starts one; (c) unregistered repo or solution outside the repo is refused; (d) edition mapping for Normal and Insiders. Files: src/ScriptHelper/src/RequestHandler.cs, src/ScriptHelper/src/BrokerRuntime.cs, src/MCP/Core/src/ElevatedLaunch.cs, DevenvLauncher.cs, IdeInstanceLifecycle.cs, tests. Done when: tests green and a live elevated open with the setting on shows no prompt.

### Unit 5: Signed repo settings, docs, live check
Status: pending

Signed setting: the settings data is signed (not the exe) and lives in the repo. Used by unit 4 for VS open, and for installers built from code: ask whether they should run automatically, store the answer in the signed repo setting. Other installers (extensions, tools that change the system) always get a UAC. SMS installer is built locally and follows the same signed-setting rule. Document the single-broker rule and its exceptions: secrets, approvals and registration, stop, install and uninstall, first install. Fix script-helper-install.ps1 header vs ServiceActions. Update src/ScriptHelper/README.md, SKILL.md, docs/features.md, docs/ide-bridge.md (DocsMatchCodeTests). Log tool gaps in ~/.claude/docs/dogfood.md. Live check on an installed build from wip with the new pins and approvals: tray reinstall broker down and up, setup batch (one UAC), VS open with setting on and off, a declined prompt, two simultaneous requests, stop broker. Record UAC counts. Live checks need the user's yes in chat before any elevated run.
