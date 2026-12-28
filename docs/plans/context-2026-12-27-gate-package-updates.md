## problem 2026-12-28 08:18
Flagged areas from the unit 1 review, to fold in before the next pass: lite changed-file mapping (ForEachChanged inputs and the rules for deleted, renamed, gitlink and unowned files); placeholder substitution and the covers comment placement; coverage rules per verb; submodule ownership (which projects the root update excludes); WorkingDirectory execution per step; the Installer MSBuild override; RepoRules behaviour for non-object JSON and bad values.

## goal 2026-12-28 08:18
The gate applies package updates itself, respecting each project's .NET major (net10 takes 10.x packages, not 11.x unless asked), one commit per package, and runs the lite or full checks over what changed. The gate's update step replaces the advisory outdated line.

## goal 2026-12-28 08:20
Decisions from the user: (1) Lite commits first, then runs: the package update and verify steps run after the commit, so a dirty tree is not a skip reason. (2) Full mode: build and test verify steps run for every submodule, per folder, on every run, not for one named .sln and not only for changed submodules.

