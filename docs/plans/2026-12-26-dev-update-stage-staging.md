# dev-update-stage: separate fill, public key only, strict version (split from service-install-staging-followup)
State: draft

## Units

### Unit 1: dev-update-stage copies only the public key
Status: pending

Stop copying the private key anywhere in scripts/dev-update-stage.ps1 (today it is copied into updates\keys before icacls, lines 30-33). The Host loads only dev-public.key (src/Tray/Host/src/Program.cs:46). Keep the public key copy to updates\keys.
- [ ] Red: a dev-private.pem planted in the staged package is refused with a specific message and nothing reaches updates\<Version>.
- [ ] Red: after a run, no dev-private.pem exists under updates or any install target.
- [ ] Control: dev-public.key still reaches updates\keys.
- [ ] Implement; repin dev-update-stage.sha256; tests green. Put path and copy-plan logic in testable functions so the reds fail for the right reason, not on the admin check.

### Unit 2: Dev key root and fill-dev-staging, prepared like staging
Status: pending

Dev public key lives in a separate admin-only root, %ProgramData%\AiDevHelpersDevKeys, prepared with the same prepare function as the installer fill (no-follow remove, create with an admin-only SD, verify before copy). scripts/fill-dev-staging.ps1 (new, pinned, shipped by scripts/build-package.ps1) copies a chosen dev package into staging and the public key into the key root. It needs the dependency on the staging-folder unit's prepare function (service-install-staging-followup unit 1).
The broker's Allowlist.cs gets a key-root token next to the staging token, and RequestHandler walks the key root as well as staging.
- [ ] Red: a pre-created key root, or a junction at it, is replaced without following the link before the fill copies.
- [ ] Red: the fill refuses a key root that is not admin-owned.
- [ ] Red: the key-root token expands only to the key root, and the broker walks it.
- [ ] Implement; repin; tests green.

### Unit 3: fill-dev-staging is refused by name in the broker
Status: pending

A missing manifest entry is bypassed by allow-all, folder allow and user allow (src/ScriptHelper/src/RequestHandler.cs:271-294). Add a by-name hard refusal of fill-dev-staging.ps1 in Decide, before those checks. It runs only through a direct UAC prompt.
- [ ] Red: under allow-all, a request to run fill-dev-staging.ps1 through the broker is refused.
- [ ] Red: under folder allow and user allow, the same refusal.
- [ ] Red: SourceFolderManifestTests finds no manifest entry for fill-dev-staging.ps1.
- [ ] Implement; tests green.

### Unit 4: Strict -Version and token-only -KeyDir and -PackageDir
Status: pending

-Version matches a strict regex ending in \z, for example ^\d+\.\d+\.\d+(-[A-Za-z0-9.-]+)?\z, validated in a testable function before the admin check, so "", ".", "..", "keys", separators and a trailing newline are refused with the specific message and nothing is removed. -Version stays "*" in the manifest (.aidevhelpers/elevated.json:7). -KeyDir and -PackageDir require the staging or key-root token exactly.
- [ ] Red: each bad -Version value is refused with the specific message, tested on the validation function without elevation.
- [ ] Control: a valid version passes validation.
- [ ] Red: -KeyDir and -PackageDir other than their tokens are refused.
- [ ] Red: SourceFolderManifestTests rejects a wildcard on -KeyDir and -PackageDir only.
- [ ] Implement; repin; tests green.

### Unit 5: Broker trust for dev-update-stage
Status: pending

InstallSourceRefusal (src/ScriptHelper/src/RequestHandler.cs) assumes one flag and two arguments, so dev-update-stage needs its own six-argument branch, and the Walk condition is extended to cover it. An admin-owned staging folder runs; an untrusted one is refused with the staging reason asserted.
- [ ] Red: dev-update-stage with an untrusted staging folder is refused with the staging reason.
- [ ] Red: with an admin-owned staging folder it runs (a non-elevated fake run, or the test seam).
- [ ] Implement; tests green.

### Unit 6: Verify dev-update-stage on an installed root
Status: pending

Needs the user's yes for the install. Run from wip.
- [ ] With the user's yes, run a dev fill and a dev update; record the result.
- [ ] Exit 2 (no broker answer) is recorded as not verified.
- [ ] Record any failed step as a new unit.
