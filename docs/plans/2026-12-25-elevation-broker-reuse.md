# Route all elevation through one broker to cut UAC prompts
State: draft
Change: Review: original unit 1 could not go red. User chose broker lifetime = whole logon session.
Change: Review findings folded in; user decisions: installers/tools UAC unless a signed repo setting says otherwise; approvals and registration keep UAC; secrets ask first; VS open gated by a signed repo setting in the repo (unset = ask); broker stays up for the logon session.
Change: Second review folded in. User decisions: reinstall only with signed repo setting; service install restricted to one admin-only folder; a denied brokered reinstall shows the reason and stops; VS open decided by the signed setting alone (replaces allow-all).

## Units

### Unit 1: Signed repo setting (build first)
Status: pending

Define the setting before any unit that uses it. File lives in the repo (.aidevhelpers/), not the main install. Format: JSON with repo id, root, version and the decision values. Signed by an elevated step (as AllowAllStore is signed), verified by the broker with a key it trusts. The signature binds repo root, version (rollback protection) and the setting key. Failing tests first: unsigned is refused; tampered is refused; signed for another repo is refused; stale version is refused; valid is accepted. Files: src/Common (new settings type), src/ScriptHelper/src (verify and write), tests. Done when: tests red before, green after.

### Unit 2: One broker start gate across processes; no idle exit
Status: pending

Failing tests first: two BrokerSession instances in separate processes do not both raise UAC. Use a named semaphore scoped Local\ (a Mutex is thread-affine and EnsureRunningAsync releases after awaits). Shared decline timestamp lives in a small file under the admin-only data root, read through an injectable seam so two instances can be tested in one process. A missing broker exe returns a cannot-start result, not a thrown Win32Exception. A broker with no mode file is detected before the UAC prompt. Tray ForInstall shares one instance per process. Broker has no idle timeout: remove the 30-minute exit in broker/Program.cs and BrokerRuntime.cs (line ~296); test that it survives an advanced clock. Files: src/ScriptHelper/src/BrokerSession.cs, src/ScriptHelper/client/Broker.cs, src/Tray/Tray/src/TrayApp.cs, src/ScriptHelper/broker/Program.cs, src/ScriptHelper/src/BrokerRuntime.cs, tests.

### Unit 3: Reinstall through the broker, gated by signed setting
Status: pending

Reinstall runs only when the signed repo setting (unit 1) allows the broker route; otherwise it keeps its own UAC. Fixed install source: the broker accepts only %ProgramData%\AiDevHelpers\repair and refuses any other SourceFolder; drop the -SourceFolder wildcard from installer/package.elevated.json. Failing test first: SourceFolder equal to the install folder is refused (reinstall would delete its own source). Denied or stale approval (after a package update): show the reason and stop, no fallback, tested. Pins: the reinstall entry lists service-install.ps1, service-uninstall.ps1 and both .sha256 files so the staged fingerprint covers siblings. Per-script RunTimeout keyed on package root plus script name, kept below the client's 10-minute wait; tested. Tray submits in-process so a client is not killed mid-run; the result is read from last-action.json. Files: src/Tray/Tray/src/ServiceActions.cs (lines ~49-55), src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/src/UacScriptRunner.cs, ServiceActionsTests, ServicesViewModelTests (lines ~143-149), src/ScriptHelper/src/RequestHandler.cs (timeout), src/ScriptHelper/client/RunHost.cs, installer/package.elevated.json, build-package.ps1 (manifest lines ~68-73), scripts/script-helper-install.ps1 (approval line; -WritePin on script-helper-install.sha256). Done when: tests green; live reinstall reports its result after the tray restarts; the restart owner is named in the code.

### Unit 4: Setup batching: no UAC without chat yes
Status: pending

Premise corrected: RunHost.ElevatedStep sends register, approve and allow-script without --approved-in-chat, so each raises a UAC and then fails (Program.cs:226, SetupHost.cs:72-85). Failing test first: `run` with no chat yes raises zero elevations and only prints the hint. Batch through an explicit --approved-in-chat verb that does register plus approve-all in one elevated run, one UAC total. Multi-step argument format specified in the test. Broker start counts as its own UAC (RunHost.SendAsync), so the intended order and count is: at most one broker UAC and one setup UAC per run. Files: src/ScriptHelper/client/RunHost.cs, src/ScriptHelper/client/Program.cs, src/ScriptHelper/src/SetupHost.cs, RunFlow.cs, SetupCli.cs, ElevatedStepArgs.cs, tests.

### Unit 5: VS open via broker, gated by signed setting
Status: pending

The signed repo setting (unit 1) alone decides; allow-all is no longer consulted for this route (user decision). Enforced in the broker's RequestHandler.Open, with a test that an unset or unsigned setting refuses. Accept every edition the caller passes: Community, Professional, Enterprise, Release, Preview, Normal and Insiders (RequestHandler.cs:169 accepts only two today); tests cover each. Unset setting: the MCP caller asks the person (the broker cannot ask); the flow and seam are specified, with tests for unset, declined and RelaunchElevated. scripthelper open calls EnsureAsync; a down broker starts one. Files: src/MCP/Core/src/IdeSolutionOpener.cs, DevenvLauncher.cs (line ~135, synchronous open needs a seam), IdeInstanceLifecycle.cs (line ~79), src/MCP/Core/src/ElevatedLaunch.cs, src/ScriptHelper/src/RequestHandler.cs, BrokerRuntime.cs, src/ScriptHelper/client/Program.cs, tests. Done when: tests green; a live elevated open with the setting on shows no prompt.

### Unit 6: Docs, exceptions, live check
Status: pending

Out of scope for this plan: SimpleModelServer local build and the secrets change prompt (both stay on direct UAC; secrets asks each time whether to use elevation, to be planned separately). Document the single-broker rule and its exceptions: secrets, SMS installer, stop-broker (deadlocks inside the broker), approval and registration steps, first install, install and uninstall. Fix script-helper-install.ps1 header to match ServiceActions. Update src/ScriptHelper/README.md, SKILL.md, docs/features.md, docs/ide-bridge.md (DocsMatchCodeTests). Log tool gaps in ~/.claude/docs/dogfood.md. Live check on an installed build from wip with new pins and approvals: tray reinstall (setting on and off), setup batch (one UAC), VS open with setting on and off, declined prompt, two simultaneous requests, stop broker. Record UAC counts. Live checks need the user's yes in chat before any elevated run.
