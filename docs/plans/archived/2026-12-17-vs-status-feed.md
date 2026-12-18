# VS status bar event feed
State: draft
Change: Sonnet review folded in; user chose to poll NuGet restore status.

## Units

### Unit 1: Feed core (pure logic)
Status: done
Commit: bad3cd2e

Goal: a bounded in-memory feed of events, independent of VS types.
- Core/src: FeedEvent(Time, Kind, Severity, Text); StatusFeed with Add, Latest, Snapshot (bounded, default 200) and a change notification; IStatusTextSink (SetText, Freeze, Release) so the writer needs no VS types.
- Red test first in src/Installers/Vs2026/Core/tests (net48 xunit, next to QuiesceGateTests): ordering, bounding, change notification.
Done: tests green; lite gate green.

### Unit 2: Event sources from the existing hub
Status: done
Commit: ce154e3e, af29d335 (hub bridge), a649711f (restore). Deviation: restore uses VsRestoreProgressEvents (MEF), not IVsSolutionRestoreStatusProvider; these events report no failure.

Goal: feed the four event kinds without a second set of VS subscriptions.
- Consume the events BridgeHost already publishes to EventHub (BridgeHost.cs ~271-294: SolutionEvents, BuildEvents). Do not subscribe again.
- Build failures: count from OnBuildProjConfigDone(success) (BridgeHost.cs:135); OnBuildDone carries no failure count.
- Solution ready: use IVsSolutionLoadEvents.OnAfterBackgroundSolutionLoadComplete or KnownUIContexts.SolutionExistsAndFullyLoadedContext (choose in this unit; DTE SolutionEvents.Opened fires before background load finishes).
- NuGet restore: poll NuGet's IVsSolutionRestoreStatusProvider after load (IsRestoreCompleteAsync) and report started, finished or failed. Verify the API and the package reference (check Directory.Packages.props for central package management) before writing code. Ready = fully loaded and restore complete.
Done: a fake hub and a fake restore status drive the feed in tests; each kind has a test.

### Unit 3: Status bar writer
Status: done

Goal: the status bar shows the newest event.
- Writer implements IStatusTextSink over IVsStatusbar on the UI thread.
- On each event: SetText(latest text). Failures: FreezeOutput(1) so VS does not overwrite, and Release on the next event, on solution close, and in Dispose.
- Note: ShellActions.SetStatus (ide_set_status) does not freeze and will overwrite the feed; leave it, document it.
- Null SVsStatusbar: log and continue, never throw.
Done: writer tests with a fake sink; freeze/release paths covered.

### Unit 4: Startup order
Status: done

Goal: the feed exists before the solution events it reports.
- FeedBootstrap (testable class, Core) holds the ordering: create feed and writer, add 'Extension started', then attach sources.
- BridgePackage.InitializeAsync (BridgePackage.cs:31-47) calls FeedBootstrap before GetServiceAsync(DTE) and BridgeHost.Start.
- The package may load after a solution started opening (AutoLoad on NoSolution/SolutionExists, BridgePackage.cs:23-24): if the solution is already loaded, report 'Solution loaded' from current state at once.
Done: FeedBootstrap test asserts the first event is 'Extension started' and sources attach after it.

### Unit 5: Lifecycle and relation to existing UI
Status: done

Goal: clean unsubscribe, no change to tool window or command.
- Dispose (BridgePackage.cs:49-57): release freeze, unsubscribe sources, dispose writer.
- BridgeToolWindow and BridgeStatusCommand (BridgePackage.cs:22,46) are unchanged; the feed is status bar only.
Done: Dispose test where possible; manual check in unit 5.

### Unit 6: Verify in the IDE (done; restore line not seen on screen, events verified in log)
Status: done

Goal: prove the feed in real Visual Studio.
- Build the installer package; install with scripts/update-vs-extension.ps1 (VS closed, one installer run; check Community and Insiders). Any elevated step needs the user's yes in chat first.
- Open a large solution and a .sln through the bridge (ide_launch_instance, terminal_session): confirm 'Extension started', load ready, a restore message, and a failed build.
Done: results recorded in the plan.
