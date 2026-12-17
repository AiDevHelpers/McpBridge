# Tool policy written by the service on the tray's click (retire set-tool-policy.ps1)
State: approved

## Units

### Unit 1: Red tests: policy write goes through the service only
Status: pending

Source: Unit 11 DECIDED 2026-12-13. Write failing tests first: (a) the service accepts a policy write from the tray identity and writes ProgramData\AiDevHelpers\mcp-http\policy\policy.json; (b) a write from any other caller (a client process, an unelevated user without the tray identity) is refused and the file is unchanged; (c) MCP.Http reads the same file and applies deny/request/allow as before. Record the red runs in this unit.

### Unit 2: Service policy writer and channel
Status: pending

Revised 2026-12-17 after Sonnet review. The writer is the LocalSystem Host (src/Tray/Host/src/Program.cs), not MCP.Http: MCP.Http runs in the user session, and the policy folder is admin-only, so only the Host can write policy.json. Add a SetPolicy verb to TrayMessage (src/Tray/Contracts/TrayPipe.cs) served by TrayPipeServer, with a reply carrying the stored policy. Do not touch ClientAdmin.cs (same-user pipe, MCP.Http). The Host validates categories and values against ToolCatalog.Categories, writes atomically (temp file then move within the folder), and creates the admin-only policy folder ACL (move that logic from scripts/set-tool-policy.ps1:44-50 into the Host or service-install). Caller check (user decision 2026-12-17: "Check caller image"): the Host reads the client PID via GetNamedPipeClientProcessId and accepts the write only when its image path equals the installed AiDevHelpers tray exe under Program Files and the caller runs in the active console session. Clients get read access only. No fallback path to the elevated script.

### Unit 3: Tray Policy tab writes through the service
Status: pending

The Policy tab (files row and others) calls the service write message instead of running scripts/set-tool-policy.ps1. Tests: the tab's view model sends the change and shows the stored value; a refused write shows the error. No UAC prompt is needed for the tray user path; confirm on screen.

### Unit 4: Retire set-tool-policy.ps1
Status: pending

User decision 2026-12-17: remove them. Delete scripts/set-tool-policy.ps1, scripts/set-tool-policy.sha256, its entry in .elevated.json, and its approval. Run scripthelper verify on the repo to confirm no stale approval remains. Check no doc or test still names the script (grep); update the Unit 11 line to point at the service path.

### Unit 5: Live check and record
Status: pending

On the installed wip service: set request, deny, allow from the tray; for each, run a stdio client tools/list and record the result in the plan (deny hides the 3 files tools; request lists them; allow lists them). Restore policy.json to the original value afterwards. Commit results on local wip; no push.
