# Tray tab listing always-allowed tools, with per-tool remove
State: approved
Change: User asked that the tab reset tool approval: each tool gets a "Reset approval" button; the tool then asks again.

## Units

### Unit 1: Red tests: store lists and resets single tools
Status: done (f03f7243; AlwaysAllowStoreTests cover List and Reset)

Failing tests in src/Tray/Tray/tests/AlwaysAllowStoreTests.cs: List() returns the saved tools in order; Reset(name) (the 'Reset approval' action) drops one tool, keeps the rest, is case-insensitive, and does nothing for an unknown name. Record the red run. Done when the tests fail to compile or fail for the missing members.

### Unit 2: Store: List and Reset
Status: done (f03f7243)

Add List() and Reset(toolName) to AlwaysAllowStore (src/Tray/Tray/src/AlwaysAllowStore.cs), using the existing lock and Save path. Done when unit 1 is green and the existing Add, Contains and Clear tests still pass.

### Unit 3: Tray tab: always-allowed tools with Reset approval
Status: done (ffd667e1; tray tests 346 of 346 pass)

Add a tab to the tray status window (src/Tray/Tray/src/) listing each always-allowed tool with a 'Reset approval' button. Reset calls AlwaysAllowStore.Reset and refreshes the list. Empty state is shown when no tool is always-allowed. Strings go in Strings.resx. Failing test first for the view model (list shown, reset updates store and list). Done when the view model tests pass and the tab builds.

### Unit 4: Live check and record
Status: pending (code is on wip; needs a tray build and install from wip, with a yes in chat)

In the installed tray: the tab lists the tools in always-allow.json; Reset approval drops one tool and the next call to that tool asks again; Clear always-allowed tools still empties the list. Record the result in this plan. Needs a build and install from wip (a yes in chat first).
