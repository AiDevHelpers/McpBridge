# Triage the 12 in-progress plans: done, superseded or remaining
State: draft

## Units

### Unit 1: Triage 2026-11-20-script-helper
Status: done (triaged 2026-12-20). Findings on wip: the broker host, heartbeat, stop, idle timeout, audit log, admin-only directory ACL (AdminOnlyDirectory.cs) and the hidden RunAs start (BrokerSession.cs) are in code, so the Phase 5 "partial" note is stale. Still open: the manual hidden-window check and a live non-admin ACL check, both needing UAC on this machine. Phase 6 is superseded by 2026-11-24-single-helper-exe. Phase 7 docs: README.md exists and was updated in 7b3b748c. Outcome: remaining = the two manual checks (fold into 2026-11-24-single-helper-exe unit 5) and the Phase 7 confirm; then close this plan as done.

Status line: Phases 1-4 done; Phase 5 broker partial (hidden-window and non-admin ACL checks open); Phase 6 superseded by 2026-11-24-single-helper-exe; Phase 7 docs to confirm. Check: the Phase 5 checks in code and tests on wip. Outcome: mark Phase 6 superseded; either finish Phase 5 and Phase 7 (remaining) or close the plan as done with those items moved to a new plan. Done when the plan has one of those two outcomes recorded.

### Unit 2: Triage 2026-11-24-single-helper-exe
Status: pending

Status line: units 1-4 built; unit 5 live checks (dogfood rows 18 to 20) open. It supersedes 2026-11-20-script-helper Phase 6. Check: whether unit 5's live checks ran and were recorded in dogfood. Outcome: done (close the plan) or remaining (live checks to run). Done when recorded.

### Unit 3: Triage 2026-11-25-project-scaffolding-impl
Status: pending

Status line: PR1 (U1-U10) and PR2 (U11-U14) merged to wip (PRs #10-#13); follow-ups #16 and #17; U13 live elevated workload install open; scripts/workload-install.ps1 missing. Check: whether workload-install.ps1 exists on wip now (it may have been added since the audit). Outcome: remaining (U13 live install) or done. Done when recorded.

### Unit 4: Triage 2026-11-25-project-scaffolding-tools
Status: pending

Status line: design implemented per 2026-11-25-project-scaffolding-impl; archive with it after the U13 live install. It has no separate work. Outcome: archive together with unit 3's plan when that closes.

### Unit 5: Triage 2026-11-25-vs-api-coverage
Status: pending

Status line: phases 0-5 and 6.1-6.3 built in code; 0.3 decided 2026-12-07 (coexist); 6.4 deferred; live VS checks not recorded. Check: whether live VS checks for phases 0-5 were run (none recorded). Outcome: remaining (live checks) or done with 6.4 moved to a new plan. Done when recorded.

### Unit 6: Triage 2026-11-27-ide-file-edit
Status: pending

Status line: U1-U4 built (9d24dcc, 6db5e2c, ToolsetFileEditMapper); U3 VS MSBuild gate and U5 gates to confirm. Follows the decision full bridge engine (2026-11-27). Check: whether the U3 and U5 gates pass on wip. Outcome: done or remaining (U3, U5). Done when recorded.

### Unit 7: Triage 2026-11-27-wsl-and-container-tools
Status: pending

Status line: U1-U8 done (760d582, 18b2768); U9 open: full gate and Podman and running-container live checks. Check: whether U9 was run (the full gate ran partly on 2026-12-19; Podman and container live checks not recorded). Outcome: remaining (U9) or done. Done when recorded.

### Unit 8: Triage 2026-11-30-code-context-index-and-secrets
Status: pending

Status line: units 1-6, 7, 8, 9a, 9b, 9d, 9e done; 7b, 9c, 10, 11, 12 partial; unit 13 partly merged (secrets page not built). Started 2026-12-02. Check: which partial units are still needed for the goal. Outcome: remaining (7b, 9c, 10, 11, 12, 13) with each marked needed or dropped. Done when each partial unit has a decision.

### Unit 9: Triage 2026-12-02-sms-install-upgrade-repair
Status: pending

Status line: S1 done; S2 and S3 done in code (cbad948, ceb10a5, 8686729) with live checks pending; S4 full gate pending. Check: whether the live checks for S2 and S3 ran. Outcome: remaining (live checks, S4 gate) or done. Done when recorded.

### Unit 10: Triage 2026-12-04-idehelpers
Status: pending

Status line: units 1-4, 5a-5b, 7 and 9 done; 5c, the unit 6 live check and the unit 8 NuGet publish held by the user (2026-12-07). Draft, not approved. It supersedes the unit layout of 2026-12-04-solution-new (its unit 1 is committed on feat/solution-new). Outcome: superseded by this plan's successor, or remaining (5c, 6, 8) pending user decisions on the NuGet publish. Done when the user has decided the held items.

### Unit 11: Triage 2026-12-04-solution-new
Status: pending

Status line: units 1-4 and 6 done; unit 5 partial (no launch of a non-running preferred IDE, no open-after-create). Superseded in unit layout by 2026-12-04-idehelpers. Outcome: superseded (close as superseded, moving unit 5's gaps to the idehelpers plan) or remaining (unit 5). Done when recorded.

### Unit 12: Triage 2026-12-05-db-layer-efcore
Status: pending

Status line: DB-1 to DB-4 and DB-7 done on wip; DB-5 live embed check open; DB-6 tools not wired. Check: whether DB-6 tools are still wanted. Outcome: remaining (DB-5, DB-6) or done with DB-6 dropped. Done when recorded.
