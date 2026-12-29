## goal 2026-12-29 00:09
Give plugins what plan B (migrating Container and WSL helpers) and AI authors need: logging through ILogger, declared config sections with secret keys kept out of the settings file, settings and policy contributions, hosted services, and an authoring kit (manifest generated from code, validator with stable error codes, analyzers, scaffold, docs, one-shot dev loop, AI author trial). Plugins never see the host's service collection; no behaviour a plugin does wrong may take down the server.

## problem 2026-12-29 01:09
User decisions 2026-12-28, unit 1: plugin capabilities are a fixed XSD enum (Process, Network, FilesOutsideData; Model added in schema 4). PluginApiVersion stays 1 despite removing IPluginContext.Configuration (alpha only).

## problem 2026-12-29 01:39
User decisions 2026-12-28, unit 2: (1) global plugin values live in an admin-only file in the plugin store folder; set/reset need elevation. (2) repo scope needs no elevation. (3) the "Also here" items (repositories, resolver, settings-schema.json, core-key contribution, tray action channel) move to a new unit after unit 3. Slices from the review: Plugins scope default GlobalOnly + public validator; writer safety; cross-process lock; plugin settings store; audit; value source and host wiring; hosted-service outcomes; status errors; CLI; docs.

## problem 2026-12-29 04:31
User decisions 2026-12-28, unit 4: (1) a button click is the approval; only High or Critical actions prompt, so SettingAction gets a danger level. (2) no action runs when the plugin is Deny or unset. (3) the tray screens are part of this unit. Slices from the review: A Plugins: SettingAction danger in contract, XSD and reader, and one public effective-value function shared by the loader and the host. B resolver over the store for plugin and core settings (sources, Inherited/Custom, Customize, Reset, TightenOnly on write, ignored values reported). C settings-schema.json. D policy items: storage, writer, enforcement. E action channel: per-user pipe with client image check, shared invoker with tool calls, reason and subject, audit. F tray screens; global plugin values are written through the elevated plugins config command.

## problem 2026-12-29 04:59
User decisions 2026-12-28, unit 5: (1) add a small read-only MCP tool that lists log sources and reads one, so AI authors see their plugin's errors. (2) plugin lines go only to logs\plugins\<id>\, not the shared log. Slices: guarded logger; sink clock, prune, scopes, folder check; per-plugin factory with live level; secret masking; CLI log-level; LogHelper source and MCP tool; tray list.

