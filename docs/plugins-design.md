# Plugin system design (plan A unit 0b)

Date 2026-12-25. Source of detail: docs/plans/2026-12-16-plugin-system.md items 1 to 37 and its unit 0b resolutions R1 to R12; spike results in docs/plugins-spike-findings.md. This file moves to the Plugins repo `docs/design.md` when that repo has a worktree.

## Threat model and scope of v1

- In-process plugins are first-party, signed by the release key, honest but possibly buggy. Approval tickets, danger floors and name reservation stop mistakes, not attackers.
- Hostile code (every third-party plugin) runs only out of process under the plan I adapter. Third-party install is refused until that adapter passes spike check 9.
- v1 loads plugins in the Http host only. The stdio server loads none and refuses tools that need approval (no approval channel).
- A trust record binds plugin id to manifest hash in v1; plan C adds the publisher key. Built-in ids are reserved by the release-signed list.

## Loader

- Hand-rolled collectible `AssemblyLoadContext` per plugin. Assemblies are read once, hashed and loaded with `LoadFromStream` (no check-then-load race). The host's Core, MCP SDK and M.E.DI resolve to the host copies; the shared contract context holds Common.
- Plugins load before `AddMcpServer` completes. Loading or unloading assemblies needs a restart; enable, deny and the visible tool list change at runtime.
- Limits: 1 s per plugin, 3 s total, enforced. Soft budget 300 ms or 15 percent over baseline for 10 warm plugins; cold and real-plugin numbers are a unit 6 exit criterion.

## Tools and policy

- One registration API, `IToolRegistry` (unit 0c), read by `ToolCatalog`, `ToolClassification`, `AddReasonSchema` and the policy parser. The spike hook (`PluginToolRegistry`) is its prototype.
- Every plugin tool carries a descriptor (`[SafeTool]` or `[DangerousTool(level)]`) and a default mode; a tool without one is rejected at registration. Built-in tool names are reserved; a plugin cannot lower a danger level or take another plugin's name.
- Each plugin id is its own policy category and item. A policy file may name registered plugin ids.
- Precedence: a repo can only tighten; the effective mode is the most restrictive of the plugin-id item and the category mode; the descriptor `DefaultMode` applies when neither is set.
- An unknown tool name at call time is refused and audited as an integrity fault; it is never prompted and never level None.

## Settings

- A plugin declares settings in `plugin.xml`; the host stores them as `plugins.<id>.<key>`. Other and inactive sections are kept as they are, and a file that cannot be read is never written over.
- Global values are in `%ProgramData%\AiDevHelpers\plugins\settings.json` and count only while administrators alone can write it. Repo values are in the repo's `.aidevhelpers\config.json` and count only for a setting that allows them; which repo follows the folder of each request.
- Secrets are never written to or read from these files.
- `plugins config get|set|reset` changes them. A global change needs an elevated terminal, a repo change does not. Each change is logged without its value: global ones in `%ProgramData%\AiDevHelpers\logs\settings-audit.log`, unelevated repo ones under `%LocalAppData%`.
- A loaded plugin's status lists ignored values and failed hosted services by code and key or class name.

## Contracts and tickets

- Provides and requires (id, version range, optional). Providers load first. Any trusted plugin may provide; a contract binds to the first provider enabled for it (`plugins bind` switches it). A consumer gets a proxy, never the implementation.
- A dangerous cross-plugin call needs an `ApprovalTicket`. The host proxy, not the provider, redeems it: host-side record by nonce bound to caller, provider, method and arguments hash, single use, 30 s expiry. The constructor is public, so a made-up ticket is refused by the record, not by the type. Forged, replayed, wrong-caller, wrong-method, wrong-arguments and expired tickets are refused.
- Child service providers are the one documented service-locator exception; the allow-list is logging, settings, localization, http access, approval and events.

## Deferred, with no v1 impact

Gallery format (NuGet v3 versus a custom Ed25519 index) goes to plan C. The license is asked of the user at repo publishing. Out-of-process child tool names are registered at runtime through the same registry in plan I.
