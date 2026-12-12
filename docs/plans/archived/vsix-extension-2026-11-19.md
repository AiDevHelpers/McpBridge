> Historical: paths in this document predate the 2026-11-20 reorg (AiDevHelpers.McpBridge).

# Visual Studio VSIX for AiDevHelpers.Bridge, 2026-11-19

Status (2026-12-07): archived by the user's decision. Open items (Community path, InstalledProductRegistration, end-to-end check) are not planned; branch and paths predate the reorg. Original status as of 2026-11-19. Branch: feature/ide-bridge-vsix (from origin/dev). Work is uncommitted.

## Done

- [x] VSIX project at src/AiDevHelpers.Installers.Vs2026.Installer (classic VSSDK, net48, in-process).
- [x] Package starts the bridge on load (BridgePackage) and registers a Tools-menu command "Show IDE Bridge Status" that writes to an Output pane (BridgeStatusCommand).
- [x] Command table (VSCommandTable.vsct) compiles with 0 errors.
- [x] Builds with 0 errors using the VS-installed MSBuild.exe (`dotnet build` cannot run the VSSDK tasks).
- [x] Produces src/AiDevHelpers.Installers.Vs2026.Installer/AiDevHelpers.Installers.Vs2026.Installer.vsix.
- [x] Install was retried after closing Visual Studio; the installer exited with code 0.

## Open

- [ ] Verify the install: the VSIX is not confirmed in VS 18 Extensions. Check Extensions > Manage Extensions, then open the Tools menu and run "Show IDE Bridge Status".
- [x] Investigate the reported stale extensionDir: this project is already an in-process VSSDK/net48 VSIX. The source manifest has no `extensionDir`; the built package has `kklsjkso.obx`, and the reported `j30o0obs.15i` directory is absent from this profile. An in-process port does not apply here.
- [ ] Remove hardcoded VS 18 Community path in the csproj (VsSdkTargetsPath, TemplateOutputDirectory). Resolve it from the VS install instead.
- [ ] Align Microsoft.VisualStudio.SDK with the resolved version (18.11.1036 is used; NU1603 warns that 18.4.33 was not found).
- [ ] Remove obsolete InstalledProductRegistration attribute (CS0618) and use the manifest only.
- [ ] Commit the VSIX project on feature/ide-bridge-vsix, then open a PR to dev (merges into dev need approval).
- [ ] Verify end to end: IdeBridgeHealth from MCP against the running VS instance.

## Not part of this plan

- Media view playback controls (play/pause, reverse, fast-forward) under the media, as a reusable control. Location unknown; the user did not name the project. Needs the repo or path before any work.
- wip has 11 commits ahead of origin/wip from another session (migration stage 3). Do not touch without checking.
