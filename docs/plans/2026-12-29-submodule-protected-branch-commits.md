# Lite gate commits on submodules that sit on a protected branch
State: draft

## Units

### Unit 1: Submodule branch, push and merge path for the lite commit (draft; needs the user's decisions first)
Status: pending

- [ ] Cut from plan 2026-12-27-gate-package-updates on 2026-12-29 (user decision). Scope: a submodule on its own dev or main, or on a detached HEAD, with pending changes, when the superproject is not protected.
- [ ] Open decisions (ask before any work): (1) the branch name (default gate/<yyyy-mm-dd>-lite, -2, -3 on a second run the same day); (2) whether to push the gate branch to origin and merge it into the submodule's local wip, then push wip (the user's earlier answer read 'pus to wip'); (3) what happens when the submodule has no wip (default: push the gate branch, report, leave the pointer unmoved); (4) how a detached submodule with an existing branch is handled (default: fast-forward and switch when at or behind HEAD, refuse when diverged).
- [ ] CreateOrSwitchBranch (before CommitLite, before the loop in full mode) for each detached submodule with pending changes or a planned PackageUpdate; a refusal stops before any commit. Tests: call order; refusal leads to no commit and no Apply.
- [ ] CommitLite branch path: create or switch to the branch, commit, push the branch to origin, merge into the submodule's local wip, push wip, move the superproject pointer to the merged commit. Each step is in the report. A failing push or merge marks the result failed, skips that submodule's PackageUpdate, and continues; no-wip is reported, not failed. A merge conflict aborts the merge and does not move the pointer. Tests (real repos with a bare origin): HEAD is the gate branch and the commit is on it; the wip merge and push happen; the pointer is the merged commit; no-wip pushes the gate branch and leaves the pointer; failing push; merge conflict aborts; fake-committer test for each outcome.
- [ ] Tests green. Unit stays unmerged until the parent plan's unit 4 is green.
