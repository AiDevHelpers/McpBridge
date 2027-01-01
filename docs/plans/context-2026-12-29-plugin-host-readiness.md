## goal 2026-12-29 00:45
Build the host features that plugin plans B and later need and no other plan builds (long calls and progress, a process library, elevation and model access, a per-call audit log, category policy carry-over, built-in packaging), after plan E, without weakening approvals or letting a plugin harm the server.

## problem 2027-01-01 21:41
Decisions made while implementing unit 1, to fold into the unit texts when revise is allowed (after unit 1 is done): (1) The unit 1 test that a built-in calls a host contract and the host handler runs moves to unit 7, where the elevation interface is defined. (2) Host-service modes are the code's Allow, Request and Deny; the plan's Off and Ask are not modes in this codebase. (3) Reserved host ids are an exact registry (aidevhelpers.elevation, aidevhelpers.model), not the whole aidevhelpers. namespace; the namespace refusal broke the sample plugin's aidevhelpers.notes contract. (4) The validator no longer counts host contracts as missing providers; it has no test project yet.

