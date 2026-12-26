# Plugin contracts and approval tickets: one plugin calls another, and dangerous calls still ask
State: archived
Change: Fold in the Sonnet review and the user's answers: the provider binding is remembered; request and deny apply to every contract call
Change: Record the 2026-12-26 results from the installed server
Branch: feat/plugin-contracts
Worktree: F:\source\McpBridge-wt\plugin-unit9

## Units

### Unit 1: Contract declarations in plugin.xml, resolution and ordering (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=59a82ce492a0
Sonnet review, folded into the revised unit: [high] contract dll had no place in XSD, verifier or packers; [high] first-by-id let a newcomer take over (user: remember binding); [medium] pure resolver for plugins list; SchemaVersion 2; missing transitive, self-require and cycle tests; [low] range grammar.

Depends on plan 2026-12-16-plugin-system (items 4 and 24). User decisions (2026-12-26): any trusted plugin may provide; a contract binds to its first provider, remembered across restarts in the admin-only plugin store (switching needs an elevated rebind); approval prompts name the provider. Extension points are out of scope (plan H).

- [ ] Failing tests first: <Provides><Contract Id Version/></Provides> and <Requires><Contract Id Range Optional MaxLevel/></Requires>; Provides names a <Assemblies><Contract File Sha256/> entry; version and range grammar written in the XSD (MaxLevel excludes None); bad or duplicate values and self-require give a PLG code, never throw; fuzz test extended
- [ ] Manifests with these elements declare SchemaVersion 2 and the version is checked before the XSD, so an old host's refusal is understood; manifests without them load unchanged
- [ ] XSD, model, PublicAPI, PluginVerifier (contract dll listed and hashed, unlisted or changed refused), PluginTestHost and both pack-plugin.ps1 copies
- [ ] A pure resolve function (discovery + trust + policy + stored bindings) used by both LoadAll and plugins list: order, cycles (also optional ones), transitive skips, named SkipReason; a skipped provider skips the whole plugin; a newcomer never takes over a bound contract
- [ ] Done: Plugins solution tests pass

### Unit 2: Shared contract load context and guarded proxy (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=e3b3b7e19bb3
Sonnet review, folded in: [high] hash match across copies defeats ranges; forwarder unspecified (DispatchProxy, spike); contract calls bypass policy and breaker; denial must not trip the breaker; [medium] provider rejected at registration, dispose order, load context redirect, ProvideContract checks; [low] dangerous-method load check moved here.

Only the bound provider's verified contract assembly is loaded; a consumer's own copy is ignored, so version ranges work.

- [ ] Spike first (failing test): a DispatchProxy per consumer works across collectible load contexts and does not pin them (WeakReference collected)
- [ ] Failing tests with fixture provider, consumer and contract assembly: identical types; consumer 1.0 against provider 1.1 works, 1.1 against 1.0 is absent; the consumer gets only the declared contract, cannot downcast to the implementation and never disposes it; ProvideContract versus <Provides> mismatches are refused; optional-absent injects null
- [ ] Contract simple names redirect to the shared context; refuse a name colliding with a host assembly or another contract, and contract dependencies beyond Abstractions and the framework
- [ ] The proxy asks a host callback IsAvailable(provider, consumer) on every call (policy deny after load, breaker block, provider rejected at tool registration); unavailable is a typed McpException-derived error
- [ ] A contract with a [DangerousOperation] method lacking an ApprovalTicket parameter, or with non-serializable parameters on one, is refused at load
- [ ] Dispose consumers before providers (reverse PluginLoadReport order)
- [ ] Done: load, unload and isolation tests pass; the architecture test still finds no host service collection exposed

### Unit 3: Approval tickets enforced by the host proxy (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=b1bc314029ea
Sonnet review, folded in: [high] proxy redeems, not the provider; bind caller and provider in host state; derive level, operation and arguments from the method; define the argument hash; [medium] MaxLevel per (consumer, contract), keep ticket constructor public, test host injection and more cases; [low] show contracts at trust time.

The proxy, not the provider, redeems the ticket before it forwards, so a forgetful provider cannot run ungated. Operation, level, provider and the shown arguments come from the contract method and the actual values; only the reason comes from the consumer. The ticket binds caller, provider, contract, method, level and a hash of canonical JSON of the arguments (ticket and CancellationToken excluded); the provider receives a deserialized copy of what was hashed. ApprovalTicket stays public: it is an opaque id and unknown ids are refused.

- [ ] Failing tests: above MaxLevel refused without asking, keyed by (consumer, contract); another method, level, caller, provider or argument refused; argument mutated after approval has no effect; one use, concurrent double redeem, expiry (30 s)
- [ ] Consumer gets a gate scoped to its plugin id; ApprovalDeniedException derives so the host does not count it as a plugin crash
- [ ] PluginActivator.Start takes injected contracts and gate; Testing package gets a fake gate (approve, deny, record) and fake contract provider
- [ ] Done: Approvals, Loader and Testing tests pass

### Unit 4: Host wiring: policy, tray prompt and scripts (repo: McpBridge)
Status: done
Review: model=sonnet prompt=d8f8adde7510
Sonnet review, folded in: [high] Always allow must never cover a cross-plugin request; existing approval path needs changes; timeout needs a pausable deadline; request policy must apply to every contract call (user: yes); [medium] late-bound decide, submodule reference and coverage list, design doc; [low] two prompts intended.

User decisions (2026-12-26): every contract call follows the same rules as a direct tool call. Either plugin deny = refuse; either plugin request (or a dev folder, or strict policy) = ask, dangerous or not; High and Critical always ask. A consumer tool that is itself High prompts twice, on purpose.

- [ ] Failing tests: the rules above, three denials do not trip the breaker, no approval channel or closed tray or expired prompt refuses (late-bound decide, since the channel is resolved after PluginHosting.Add)
- [ ] Extend the existing approval path for an explicit level, reason, and a subject carrying caller, provider and arguments; resolve the two ApprovalGate names; the request is an ApprovalSubject so Always allow never appears or covers it (tray test)
- [ ] The call timeout pauses while the person is asked; the waiting call keeps its slot; cancelling during the prompt refuses
- [ ] Stored contract bindings in PluginStore with an elevated CLI rebind; plugins trust shows provides, requires and MaxLevel; /healthz and plugins list show them and skip reasons
- [ ] Reference Plugins.Approvals, bump the submodule pin, add new files to the guarded list in scripts/gate-coverage.ps1
- [ ] Update docs/plugins-design.md where it says in-process providers are release-key only and tickets have a host-only constructor
- [ ] Done: MCP.Core and Host tests and the coverage gate pass

### Unit 5: Sample provider and consumer, release and compatibility (repos: Plugins.Sample, Plugins, McpBridge)
Status: done
Review: model=sonnet prompt=5870539419e7
Sonnet review, folded in: [high] Sample consumes released packages, so pack a local prerelease first; [medium] name the second sample and its tools, wider integration tests; [low] old host behaviour, all three repos in the gate.

User decision (2026-12-26): two sample plugins. Notes provides a notes contract (list; delete marked High, also exposed as notes_delete); a second plugin NotesReport (aidevhelpers.notesreport, tools notes_report and notes_report_clear) consumes it.

- [ ] Pack a local prerelease of the Plugins packages into the Sample feed (no publish) and write the failing sample tests against it
- [ ] Contract project packaged into the provider zip with its hash; manifests, README, resources, version bump
- [ ] McpBridge integration tests through McpClient: deny, denied at runtime, provider absent, optional contract absent; frozen Notes 1.0.0 stays green; record that the released host skips a schema 2 plugin cleanly; update the perf baseline if load changes it
- [ ] Authoring docs; say plainly that tickets stop buggy code, not a hostile in-process plugin
- [ ] Ask before publishing the public prerelease, then move Sample to it
- [ ] Done: full gate passes for all three repos

### Unit 6: Verification on the installed server
Status: done
Commit: 15938708

Run 2026-12-26 on the installed server (build e98de3c5), sample plugins Notes 1.1.0 and NotesReport 1.0.0. Restored afterwards. Elevated steps: scripts/verify-plugins.ps1.

- [x] Install, trust and enable both samples; /healthz shows provides and requires
- [x] notes_list works; a denied clear keeps the notes; an allowed clear deletes; an ignored prompt is refused after 30 s; no Always button
- [x] A changed contract dll is skipped (HashMismatch), consumer skipped with its reason
- [x] Provider set to deny while running refuses the call; after restart the consumer is skipped (MissingContract)
- [x] Prompt shows and refuses from Visual Studio and VS Code (person's report; the server log names that client copilot-clear)
- [ ] Prompt names both plugins: not checked
- [ ] Tray closed refuses: not testable by stopping the tray, the service starts it again at once

Seen on the way:
- Plugin folders must be named after the plugin Name, not name-version.
- A dangerous call with no reason is refused without a prompt (by design).
- A denied or expired contract prompt reports 'The contract aidevhelpers.notes is not available', which does not say it was refused.
- One clear call was refused after about 5 s with no prompt seen; not reproduced, cause unknown.
- The shim exits with an unhandled IOException when the service restarts (McpRelay.ReadEventsAsync), so a chat loses the tools until it reconnects.
