# Implement: Plugin contracts and approval tickets: one plugin calls another, and dangerous calls still ask
Plan: docs/plans/2026-12-26-plugin-contracts.md
Worktree: F:\source\McpBridge-wt\plugin-unit9
Branch: feat/plugin-contracts

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Contract declarations in plugin.xml, resolution and ordering (repo: AiDevHelpers.Plugins)

Depends on plan 2026-12-16-plugin-system (items 4 and 24). User decisions (2026-12-26): any trusted plugin may provide; a contract binds to its first provider, remembered across restarts in the admin-only plugin store (switching needs an elevated rebind); approval prompts name the provider. Extension points are out of scope (plan H).

- [ ] Failing tests first: <Provides><Contract Id Version/></Provides> and <Requires><Contract Id Range Optional MaxLevel/></Requires>; Provides names a <Assemblies><Contract File Sha256/> entry; version and range grammar written in the XSD (MaxLevel excludes None); bad or duplicate values and self-require give a PLG code, never throw; fuzz test extended
- [ ] Manifests with these elements declare SchemaVersion 2 and the version is checked before the XSD, so an old host's refusal is understood; manifests without them load unchanged
- [ ] XSD, model, PublicAPI, PluginVerifier (contract dll listed and hashed, unlisted or changed refused), PluginTestHost and both pack-plugin.ps1 copies
- [ ] A pure resolve function (discovery + trust + policy + stored bindings) used by both LoadAll and plugins list: order, cycles (also optional ones), transitive skips, named SkipReason; a skipped provider skips the whole plugin; a newcomer never takes over a bound contract
- [ ] Done: Plugins solution tests pass

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: Shared contract load context and guarded proxy (repo: AiDevHelpers.Plugins)

Only the bound provider's verified contract assembly is loaded; a consumer's own copy is ignored, so version ranges work.

- [ ] Spike first (failing test): a DispatchProxy per consumer works across collectible load contexts and does not pin them (WeakReference collected)
- [ ] Failing tests with fixture provider, consumer and contract assembly: identical types; consumer 1.0 against provider 1.1 works, 1.1 against 1.0 is absent; the consumer gets only the declared contract, cannot downcast to the implementation and never disposes it; ProvideContract versus <Provides> mismatches are refused; optional-absent injects null
- [ ] Contract simple names redirect to the shared context; refuse a name colliding with a host assembly or another contract, and contract dependencies beyond Abstractions and the framework
- [ ] The proxy asks a host callback IsAvailable(provider, consumer) on every call (policy deny after load, breaker block, provider rejected at tool registration); unavailable is a typed McpException-derived error
- [ ] A contract with a [DangerousOperation] method lacking an ApprovalTicket parameter, or with non-serializable parameters on one, is refused at load
- [ ] Dispose consumers before providers (reverse PluginLoadReport order)
- [ ] Done: load, unload and isolation tests pass; the architecture test still finds no host service collection exposed

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Approval tickets enforced by the host proxy (repo: AiDevHelpers.Plugins)

The proxy, not the provider, redeems the ticket before it forwards, so a forgetful provider cannot run ungated. Operation, level, provider and the shown arguments come from the contract method and the actual values; only the reason comes from the consumer. The ticket binds caller, provider, contract, method, level and a hash of canonical JSON of the arguments (ticket and CancellationToken excluded); the provider receives a deserialized copy of what was hashed. ApprovalTicket stays public: it is an opaque id and unknown ids are refused.

- [ ] Failing tests: above MaxLevel refused without asking, keyed by (consumer, contract); another method, level, caller, provider or argument refused; argument mutated after approval has no effect; one use, concurrent double redeem, expiry (30 s)
- [ ] Consumer gets a gate scoped to its plugin id; ApprovalDeniedException derives so the host does not count it as a plugin crash
- [ ] PluginActivator.Start takes injected contracts and gate; Testing package gets a fake gate (approve, deny, record) and fake contract provider
- [ ] Done: Approvals, Loader and Testing tests pass

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 4: Host wiring: policy, tray prompt and scripts (repo: McpBridge)

User decisions (2026-12-26): every contract call follows the same rules as a direct tool call. Either plugin deny = refuse; either plugin request (or a dev folder, or strict policy) = ask, dangerous or not; High and Critical always ask. A consumer tool that is itself High prompts twice, on purpose.

- [ ] Failing tests: the rules above, three denials do not trip the breaker, no approval channel or closed tray or expired prompt refuses (late-bound decide, since the channel is resolved after PluginHosting.Add)
- [ ] Extend the existing approval path for an explicit level, reason, and a subject carrying caller, provider and arguments; resolve the two ApprovalGate names; the request is an ApprovalSubject so Always allow never appears or covers it (tray test)
- [ ] The call timeout pauses while the person is asked; the waiting call keeps its slot; cancelling during the prompt refuses
- [ ] Stored contract bindings in PluginStore with an elevated CLI rebind; plugins trust shows provides, requires and MaxLevel; /healthz and plugins list show them and skip reasons
- [ ] Reference Plugins.Approvals, bump the submodule pin, add new files to the guarded list in scripts/gate-coverage.ps1
- [ ] Update docs/plugins-design.md where it says in-process providers are release-key only and tickets have a host-only constructor
- [ ] Done: MCP.Core and Host tests and the coverage gate pass

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 5: Sample provider and consumer, release and compatibility (repos: Plugins.Sample, Plugins, McpBridge)

User decision (2026-12-26): two sample plugins. Notes provides a notes contract (list; delete marked High, also exposed as notes_delete); a second plugin NotesReport (aidevhelpers.notesreport, tools notes_report and notes_report_clear) consumes it.

- [ ] Pack a local prerelease of the Plugins packages into the Sample feed (no publish) and write the failing sample tests against it
- [ ] Contract project packaged into the provider zip with its hash; manifests, README, resources, version bump
- [ ] McpBridge integration tests through McpClient: deny, denied at runtime, provider absent, optional contract absent; frozen Notes 1.0.0 stays green; record that the released host skips a schema 2 plugin cleanly; update the perf baseline if load changes it
- [ ] Authoring docs; say plainly that tickets stop buggy code, not a hostile in-process plugin
- [ ] Ask before publishing the public prerelease, then move Sample to it
- [ ] Done: full gate passes for all three repos

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 6: Verification on the installed server

- [ ] Build and install from local wip; add policy entries and trust both samples (elevated: ask in chat first)
- [ ] List works; delete asks, naming both plugins, with no Always button; deny keeps the note; allow deletes once; no answer and tray closed refuse; a changed contract dll is refused; /healthz shows provides and requires
- [ ] Provider set to deny while running refuses the call; after restart the consumer is skipped with its reason
- [ ] Check the prompt once from Visual Studio and once from VS Code
- [ ] Record results and restore policy, trust and plugins as they were

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
