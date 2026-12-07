# Open plans

Audited against `wip` on 2026-12-07. Each row links to its plan in `docs/plans/`. Done plans are in `docs/plans/archived/`. The open-items column lists what the plan still needs; it does not repeat the full plan.

| Plan | Status | Open items |
|---|---|---|
| [2026-11-20-script-helper](plans/2026-11-20-script-helper.md) | In progress | Broker: hidden-window and non-admin ACL checks. Phase 7 docs to confirm. |
| [2026-11-24-single-helper-exe](plans/2026-11-24-single-helper-exe.md) | In progress | Unit 5: live checks for dogfood rows 18-20. |
| [2026-11-25-backlog-fixes](plans/2026-11-25-backlog-fixes.md) | Not started (not approved) | Units 1-9 not started. Answer open questions Q2, Q3, Q5-Q8. |
| [2026-11-25-project-scaffolding-impl](plans/2026-11-25-project-scaffolding-impl.md) | In progress | U13: live elevated workload install. `scripts/workload-install.ps1` missing. |
| [2026-11-25-project-scaffolding-tools](plans/2026-11-25-project-scaffolding-tools.md) | In progress | Archive with the impl plan after U13. |
| [2026-11-25-vs-api-coverage](plans/2026-11-25-vs-api-coverage.md) | In progress | Decision 0.3 (coexist reference/definition). Live VS checks. Unit 6.4 deferred. |
| [2026-11-26-tray-service](plans/2026-11-26-tray-service.md) | In progress (superseded by tray-consolidated) | Spikes B, C, D. Carried in tray-consolidated. |
| [2026-11-27-ide-file-edit](plans/2026-11-27-ide-file-edit.md) | In progress | U3 VS MSBuild gate. U5 gates and dogfood entry. |
| [2026-11-27-installer-and-update](plans/2026-11-27-installer-and-update.md) | In progress | U1: tampered-package rejection live check. |
| [2026-11-27-tray-consolidated](plans/2026-11-27-tray-consolidated.md) | In progress | Spikes B and C. Elevated service install. Unit 10b signing and release run. Manual UI checks. |
| [2026-11-27-wsl-and-container-tools](plans/2026-11-27-wsl-and-container-tools.md) | In progress | U9: full gate. Podman and running-container live checks. |
| [2026-11-28-tray-services-page-8](plans/2026-11-28-tray-services-page-8.md) | In progress | 8.6: manual UI and elevated checks. Reinstall scope to remove. |
| [2026-11-28-updater-delivery-10b](plans/2026-11-28-updater-delivery-10b.md) | In progress (code done) | Signed release run. Live update test. Release signing key. |
| [2026-11-29-ide-progress-events](plans/2026-11-29-ide-progress-events.md) | Reopened | Unit 5 docs. Folded in from follow-on-work and event-filtering: live IDE checks (phases 2, 4), full gate (phase 6), docs check (phase 8), server restart signal, ide_build waitSeconds confirm, self-test confirm. |
| [2026-11-29-tokensaver-migration-and-toggles](plans/2026-11-29-tokensaver-migration-and-toggles.md) | In progress | Unit 4: TokenSaver cleanup (in the TokenSaver repo, blocked). |
| [2026-11-30-code-context-index-and-secrets](plans/2026-11-30-code-context-index-and-secrets.md) | In progress | 7b VS parity run. 9c elevated tests. 10 TPM hardware tests. 11 real IDE check. 12 live tray look. 13 secrets page. |
| [2026-12-02-sms-install-upgrade-repair](plans/2026-12-02-sms-install-upgrade-repair.md) | In progress | S2 and S3 live checks. S4 full gate. |
| [2026-12-04-idehelpers](plans/2026-12-04-idehelpers.md) | In progress | 5c: resx keys. 6: live VS Code run. 8: NuGet publish (needs approval). |
| [2026-12-04-solution-new](plans/2026-12-04-solution-new.md) | In progress | Unit 5: launch a non-running preferred IDE; open-after-create. |
| [2026-12-05-db-layer-efcore](plans/2026-12-05-db-layer-efcore.md) | In progress | DB-5: live embed check. DB-6: wire session and savings tools. |
| [2026-12-05-tokensaver-port-stay-tools](plans/2026-12-05-tokensaver-port-stay-tools.md) | In progress | B: SemanticQualitySelfTest decision. C and D: wire session and context tools. F and G: drop old packages, cut-over (not verified). |
| [wt-standard-session](plans/wt-standard-session.md) | In progress | Elevated runas path (probe unresolved). LocalSystem interactive launch. |
| [vsix-extension-2026-11-19](plans/vsix-extension-2026-11-19.md) | In progress | Hardcoded VS 18 Community path in csproj. Remove InstalledProductRegistration. End-to-end IdeBridgeHealth check. Re-scope or archive (dated 2026-11-19). |

## Decisions needed

- 2026-11-25-backlog-fixes: answer Q2, Q3, Q5-Q8 before work starts.
- 2026-11-25-vs-api-coverage: decision 0.3.
- 2026-12-04-idehelpers: approval to publish NuGet.
- vsix-extension-2026-11-19: archive or re-scope.
