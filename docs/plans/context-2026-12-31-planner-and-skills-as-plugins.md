## goal 2027-01-01 02:47
Move the planner (plan tools and the make-plan skill) and the branch-cleanup skill out of the AiDevHelpers server into plugins that are enabled by default and shipped in the installer, with skill_get kept as a fallback that refuses when the plugin is off.

## problem 2027-01-01 02:48
Unit 7 review: rewrite stale ide-bridge.md plan and skill_get rows with plugin IDs and disabled behaviour; check clean-install default-on before toggling, including headless; verify branch-cleanup and sample plugins load and the cleanup skill works; DocsMatchCodeTests must cover plugin tools; specify expected plan and skill_get replies when disabled and re-enabled; run plan create in a scratch repo on F:\; install from local wip with the previous installer and plugin policy kept for rollback; record version, commit and each call's reply; run DocsMatchCodeTests and the lite gate.

