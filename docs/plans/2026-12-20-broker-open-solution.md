# Brokered open-solution as a C# command
State: approved
Change: User decision: the exe's SHA-256 is checked at install only, not on every open. The open kind runs only the exe at the installed path beside the broker; the pin is written and checked by the install step.

## Units

### Unit 1: Failing broker tests for the open kind
Status: done (on wip; ScriptHelper core tests 727 of 728 pass, 1 skipped)

Tests in src/ScriptHelper tests. A new request kind 'open' runs only AiDevHelpers.OpenSolution.exe at the installed path beside the broker (no per-request hash check; the SHA-256 pin is checked at install). Refused: an exe path other than the installed one, a solution that is not inside a registered repo, a missing solution file, an edition other than Normal or Insiders. Accepted: a registered repo's solution with a valid edition. Record the red run.

### Unit 2: Broker open kind
Status: done (251b11c4; on wip)

RequestHandler handles kind 'open' with the checks from unit 1; the arguments are solution path and edition, passed to the exe as separate argv items (no shell). Every decision is audited. No repo approval is needed: the exe ships with the product. The repo's allow-all is not consulted. Green on unit 1 tests.

### Unit 3: The C# command
Status: done (on wip; OpenSolution tests 3 of 3 pass)

New project AiDevHelpers.OpenSolution.exe with args <solution> <edition>. It calls DevenvLauncher.Open with the edition the broker passes. Tests for argument parsing and the edition mapping. Build output is part of the installed package.

### Unit 4: Client sends the open kind
Status: done (75db2447; on wip)

IdeSolutionOpener.TryBrokerLaunchAsync sends kind 'open' with the solution and the resolved edition instead of running .aidevhelpers/open-solution.ps1; the OpenScript constant goes. IdeSolutionOpenerTests fakes updated. Green.

### Unit 5: Pin at install and live check (needs you)
Status: partly done. The exe is published beside the broker, the pin is written (scripts/open-solution.sha256, from build-package.ps1 -WriteOpenSolutionPin) and script-helper-install.ps1 checks it before the admin check (verified: pin passes, then refuses for no elevation). Still pending: the elevated install (UAC, yours) and the live check.

The install step writes and checks the exe's SHA-256 pin (scripts/*.sha256, -WritePin, like gate-tpm). Install is elevated: you run it (UAC). Live check: ide_open_solution on an elevated solution with allow-all approved; no UAC prompt expected from the brokered path; the edition follows the repo override.
