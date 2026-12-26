# Route all elevation through one broker to cut UAC prompts
State: draft
Change: Review: original unit 1 could not go red. User chose broker lifetime = whole logon session.
Change: Review findings folded in; user decisions: installers/tools UAC unless a signed repo setting says otherwise; approvals and registration keep UAC; secrets ask first; VS open gated by a signed repo setting in the repo (unset = ask); broker stays up for the logon session.
Change: Second review folded in. User decisions: reinstall only with signed repo setting; service install restricted to one admin-only folder; a denied brokered reinstall shows the reason and stops; VS open decided by the signed setting alone (replaces allow-all).
Change: Third review and user answers: the signed setting is admin-only in the data root, not in the repo; no-TPM mode stores it admin-only too; tray reinstall is governed by the locally built tray's own signed setting. Units 3 to 5 still have open design gaps from review and need a re-plan before approval.

## Units

### Unit 1: Signed admin-only setting (build first)
Status: pending

Store the setting in the admin-only data root, never in a repo, so a user-writable file cannot be forged. Works in TPM mode and in ACL-only (no TPM) mode: ACL-only signs an empty string today (Signers.cs:40-46), so signing is only meaningful with a real signer; decide the ACL-only check in this unit and test it. Keys to define before coding: repo id or machine scope, root, version (rollback), and the decision value. Who writes it: an elevated step with the person's yes in chat, not the unelevated client. Failing tests first: unsigned refused; tampered refused; wrong scope refused; stale version refused; valid accepted; ACL-only path refuses or stores admin-only as specified. Files: src/Common (settings type), src/ScriptHelper/src (verify, write), client/Program.cs, SetupHost.cs, SetupCli.cs. Done when: tests red before, green after.

### Unit 2: One broker start gate across processes; no idle exit
Status: pending

Failing tests first: two BrokerSession instances in separate processes do not both raise UAC. Use a named semaphore scoped Local\ with a bounded wait; a stuck gate after a crashed holder returns a cannot-start result (test it). Shared decline timestamp lives in a file under the admin-only data root, read through an injectable seam. A missing broker exe returns a cannot-start result, not a thrown exception. A broker with no mode file is detected before any prompt. Tray ForInstall shares one instance per process. Remove the 30-minute idle exit (broker/Program.cs:9, BrokerRuntime.cs ~296) and rewrite or remove BrokerRuntimeTests.cs:198-243 and the README.md:131 line; test that the broker survives an advanced clock. Done when: new tests red before, green after.

### Unit 3: Tray reinstall through the broker (locally built tray only)
Status: pending

Governed by the locally built tray's own signed setting (unit 1). A released build keeps its UAC prompt. Blocked until the review findings are resolved: source must not be the repair folder (service-install.ps1 deletes repair before copying from source), the setting must be enforced in the broker's RequestHandler, and the pins must cover service-reinstall.sha256, service-install.sha256 and service-uninstall.sha256. Denied or stale approval shows the reason and stops. Done when: plan revised after a further review; no unit here starts until then.

### Unit 4: Setup batching (needs re-plan)
Status: pending

Open: the premise is partly wrong. allow-script does not raise a UAC from run (RunHost.Ask returns false); only register and approve do. The batch verb is unnamed. Needs its own review before any work. Done when: re-planned and reviewed.

### Unit 5: VS open via broker (needs re-plan)
Status: pending

Open: the signed setting alone decides (user decision). Still missing: OpenSolutionArgs.cs must accept all editions (Community, Professional, Enterprise, Release, Preview); the unset-setting flow; RequestHandler.Open uses Find not FindOrAdopt, so a new worktree is refused. Needs its own review before any work. Done when: re-planned and reviewed.

### Unit 6: Docs, exceptions, live check (needs re-plan)
Status: pending

Out of scope: SimpleModelServer local build and the secrets prompt (both keep direct UAC). Document the single-broker rule and exceptions: secrets, SMS, stop-broker, approval and registration, first install, install and uninstall, install-tool and install-workload (which go through the broker today without a setting check; decide before this unit). Live checks need the user's yes in chat before any elevated run. Done when: re-planned and reviewed.
