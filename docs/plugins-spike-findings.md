# Plugin loader spike findings (plan A unit 0a)

Date 2026-12-25. Prototype: branch `spike/plugin-loader`, commit `c859884f` (not for merge). Moves to the Plugins repo `docs/design.md` when that repo has a worktree.

## Verdict: GO

Criteria 2, 3, 4, 7 and 10 pass; cost is far inside the budget. Checks 5 and 9 were not run (see Open). No design change forced.

## Results

| Check | Result |
|---|---|
| 1 Loader | Hand-rolled collectible `AssemblyLoadContext` (about 25 lines). McMaster.NETCore.Plugins 2.0.0 is healthy (Apache-2.0, last push 2026-09-07, 13.5M downloads) but loads from file paths; plan item 11 needs `LoadFromStream` of the hashed bytes. Decision: hand-roll. |
| 2 Own context, host types | Pass. The plugin loads in its own context; Core, MCP SDK and M.E.DI resolve to the host copies, so attributes and types are identical. Tools built with `McpServerTool.Create` and registered through `AddMcpServer().WithTools(...)` before the host builds. |
| 3 Policy sees plugin tools | Fails on today's code (both catalogs scan only the core assembly). Passes with the prototype hook `PluginToolRegistry` feeding `ToolCatalog.CategoryOf/IsDangerous`, `ToolClassification.LevelOf` and the policy parser. Per-plugin category: a `deny` on the plugin id refuses its tools and `IsDenied` hides them. |
| 4 Approval ticket | Pass for honest-but-buggy plugins. Host-only constructor, host keeps the truth by nonce; forged (even by reflection), wrong caller, wrong method, wrong arguments, expired and replayed tickets are all refused. A hostile plugin can still reach host internals in-process: that is the out-of-process tier. |
| 6 Startup | Warm, tiny plugin: 1 plugin 25 ms (JIT), 5 plugins 3.5 ms, 10 plugins 5.6 ms. Budget (300 ms or 15 percent for 10) holds with wide margin. Cold start and a real plugin size are not measured; re-measure in unit 6 with the real host. |
| 7 Fail closed | Pass with the hook: a registered `[DangerousTool(High)]` plugin tool needs approval. A tool with neither `[SafeTool]` nor `[DangerousTool]` is rejected at registration. A name the catalogs do not know still has level None, so only the policy ask protects it: the registry must refuse unknown names at call time, not rely on `LevelOf`. |
| 8 Shared instance | Pass. 50 interleaved calls from two sessions on one instance; per-session state and an ambient `AsyncLocal` never crossed. |
| 10 Narrow registrar | Pass. A built-in name (`container`) is rejected and the built-in level is unchanged; a second plugin cannot take an existing plugin tool name; a plugin's own service collection cannot replace a host service; the host provider does not contain the plugin's services. |

## Design consequences for unit 0b

- Add a registration API to `ToolCatalog` and `ToolClassification` (internal, loader-only) and use it in production; the prototype is the shape.
- `ToolPolicy.TryParse` must accept registered plugin ids as categories.
- Unknown tool name at call time: refuse, do not fall through to level None.
- Plugin loading is Http-host only for v1; stdio refuses tools that need approval.

## Open

- Check 5 (ContainerHelper as a throwaway plugin): needs an adapter, because `ContainerTools` is internal with a static service. Not run; move to plan B unit 1, where it is built for real.
- Check 9 (child MCP server behind the filter chain): not run; plan I builds the adapter. Child tool names are unknown at build time, so the catalogs need runtime registration (the same hook).
- Cold-start and real-plugin startup numbers.
