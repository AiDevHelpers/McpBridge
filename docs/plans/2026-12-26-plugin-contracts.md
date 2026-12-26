# Plugin contracts and approval tickets: one plugin calls another, and dangerous calls still ask
State: draft

## Units

### Unit 1: Contract declarations in plugin.xml and discovery ordering (repo: AiDevHelpers.Plugins)
Status: pending

Depends on plan 2026-12-16-plugin-system (item 4 and item 24). Decisions (user, 2026-12-26): any trusted plugin may provide a contract; a contract binds to its first provider and the approval prompt names it. Extension points (item 4b) are out of scope (plan H). Defaults: SchemaVersion stays 1, the new elements are optional so older manifests stay valid.

- [ ] Failing tests first: manifest reader reads <Provides><Contract Id Version Assembly Sha256/></Provides> and <Requires><Contract Id Range Optional MaxLevel/></Requires>; bad id, version, range, level or duplicate gives a PLG code and never throws; extend ManifestFuzzTests with the new elements
- [ ] XSD, PluginManifest model, PublicAPI files; the contract assembly is listed with its hash and covered by the verifier (an unlisted or changed dll is refused)
- [ ] Failing tests: providers order before consumers; a cycle, a missing, denied, untrusted or failed required contract skips the consumer with a named SkipReason; a missing optional one does not; two providers of one contract id: the first by source then id order wins and the other is skipped
- [ ] Ordering in PluginHost.LoadAll; skip reasons in PublicAPI
- [ ] Done: the Plugins solution tests pass and a manifest without the new elements loads unchanged

### Unit 2: Shared contract load context and service exchange (repo: AiDevHelpers.Plugins)
Status: pending

A contract is an interface assembly. Both plugins must see the same type, while each keeps its own load context and child service provider.

- [ ] Failing test with two fixture plugins and a fixture contract assembly: the consumer calls the provider's implementation and the types are identical
- [ ] Failing tests: the consumer cannot resolve any provider service other than the declared contract; a contract not declared in Requires cannot be got; a contract version outside the range is absent; two contract assemblies with the same id and different hashes: the second is refused
- [ ] A collectible shared context per contract, loaded from the verified bytes; IPluginContext gains ProvideContract<T,TImpl>() and the consumer gets the contract by constructor injection through a forwarder in its own provider
- [ ] Provider disposed or blocked: the consumer's call fails with a typed error, never a crash; unload order is consumers first, asserted by the unload test
- [ ] Done: unload and load order tests pass, the registrar still exposes no host service collection (architecture test)

### Unit 3: Approval tickets across plugins (repo: AiDevHelpers.Plugins)
Status: pending

ApprovalGate, ApprovalTicket and ITicketRedeemer exist and are unused. Change: the gate is given to a plugin already bound to that plugin's id, so a caller cannot name another caller; the ticket also binds a hash of the operation's arguments (review finding: a ticket approved for one file must not delete another); ApprovalTicket's public constructor is removed if the redeemer lookup makes forged ids useless, otherwise documented as such (plan item 24c).

- [ ] Failing tests: request above the Requires MaxLevel is refused without asking; redeem with another operation, level, caller or argument is refused; a ticket works once and expires
- [ ] OperationApprovalRequest gains an argument summary shown to the person and hashed into the ticket; PublicAPI updated
- [ ] IPluginContext/host services give the consumer IApprovalGate and the provider ITicketRedeemer, each scoped to the plugin
- [ ] [DangerousOperation] check: a contract method carrying it must take an ApprovalTicket; a contract without that is refused at load with a PLG code
- [ ] The Testing package gets a fake gate (approve, deny, record) and a fake contract provider
- [ ] Done: Approvals, Loader and Testing tests pass

### Unit 4: Host wiring: policy and tray prompt (repo: McpBridge)
Status: pending

Decision (user, 2026-12-26): a cross-plugin operation follows the same rules as a direct tool call of that danger level: High and Critical always ask, lower levels run when policy allows. The decision function reuses the existing tool call approval path; no second prompt implementation.

- [ ] Failing tests: High asks on the tray even when both plugins are allow; Low runs when allow and asks when request; consumer or provider deny refuses; no tray reachable refuses (fail closed); the prompt names caller, provider, operation and arguments
- [ ] Failing test: the call timeout does not count the time waiting for the person's answer
- [ ] Pass the gate to the loader in PluginHosting; one audit log line per decision; prompt strings in Strings.resx
- [ ] /healthz and plugins list show provides, requires and why a consumer was skipped
- [ ] Done: MCP.Core and Host tests pass, coverage gate stays at 90 percent or more with the new paths included

### Unit 5: Sample provider and consumer, release and compatibility (repos: AiDevHelpers.Plugins.Sample, AiDevHelpers.Plugins, McpBridge)
Status: pending

Decision (user, 2026-12-26): two sample plugins. Notes provides a notes contract (list, delete a note marked DangerousOperation High); a second small plugin consumes it. Releasing packages publishes to a public feed: ask before the release.

- [ ] Failing sample tests with the Testing fakes: the consumer lists notes, deletion asks, deny leaves the note
- [ ] Contract assembly project in the Sample repo, packaged in both plugin zips with its hash
- [ ] Release the Plugins packages as the next 1.0 prerelease and move Sample to them (ask first)
- [ ] McpBridge: keep the frozen Notes 1.0.0 compatibility test green, add the consumer integration test through McpClient, update the perf baseline if load changes it
- [ ] Docs: authoring contracts in the Plugins repo README and docs/design.md; say plainly that tickets stop buggy code, not a hostile in-process plugin
- [ ] Done: full gate passes on both repos' wip

### Unit 6: Verification on the installed server
Status: pending

- [ ] Build and install from local wip
- [ ] With the two sample plugins: list works; delete asks on the tray naming both plugins; deny keeps the note; allow deletes once; provider set to deny makes the consumer skipped with its reason in plugins list
- [ ] Check the prompt once from Visual Studio and once from VS Code
- [ ] Record results in this plan; leave the server as it was found
