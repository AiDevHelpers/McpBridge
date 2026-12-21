# Tool policy written by the service on the tray's click (retire set-tool-policy.ps1)
State: done
Change: Unit 5 live check run on the installed service: tray accept, shim tools/list for allow, deny and request, restore. Pipe identity bug and console-only session rule fixed first (commit 17dc3e44).

## Units

### Unit 1: Red tests: policy write goes through the service only
Status: done
Commit: 9ffbaee8

Source: Unit 11 DECIDED 2026-12-13. Write failing tests first: (a) the service accepts a policy write from the tray identity and writes ProgramData\AiDevHelpers\mcp-http\policy\policy.json; (b) a write from any other caller (a client process, an unelevated user without the tray identity) is refused and the file is unchanged; (c) MCP.Http reads the same file and applies deny/request/allow as before. Record the red runs in this unit.

### Unit 2: Service policy writer and channel
Status: done
Commit: 17dc3e44

Revised 2026-12-17 after Sonnet review. The writer is the LocalSystem Host (src/Tray/Host/src/Program.cs), not MCP.Http: MCP.Http runs in the user session, and the policy folder is admin-only, so only the Host can write policy.json. Add a SetPolicy verb to TrayMessage (src/Tray/Contracts/TrayPipe.cs) served by TrayPipeServer, with a reply carrying the stored policy. Do not touch ClientAdmin.cs (same-user pipe, MCP.Http). The Host validates categories and values against ToolCatalog.Categories, writes atomically (temp file then move within the folder), and creates the admin-only policy folder ACL (move that logic from scripts/set-tool-policy.ps1:44-50 into the Host or service-install). Caller check (user decision 2026-12-17: "Check caller image"): the Host reads the client PID via GetNamedPipeClientProcessId and accepts the write only when its image path equals the installed AiDevHelpers tray exe under Program Files and the caller runs in the active console session. Clients get read access only. No fallback path to the elevated script.

### Unit 3: Tray Policy tab writes through the service
Status: done
Commit: 9ffbaee8

The Policy tab (files row and others) calls the service write message instead of running scripts/set-tool-policy.ps1. Tests: the tab's view model sends the change and shows the stored value; a refused write shows the error. No UAC prompt is needed for the tray user path; confirm on screen.

### Unit 4: Retire set-tool-policy.ps1
Status: done
Commit: ae6baba4

User decision 2026-12-17: remove them. Delete scripts/set-tool-policy.ps1, scripts/set-tool-policy.sha256, its entry in .elevated.json, and its approval. Run scripthelper verify on the repo to confirm no stale approval remains. Check no doc or test still names the script (grep); update the Unit 11 line to point at the service path.

### Unit 5: Live check and record
Status: done
Commit: 17dc3e44

Done 2026-12-17 on the installed wip service (commit 17dc3e44 for the pipe and session fixes). Tray Policy tab set files=request: policy.json {"categories":{"files":"request"}}, healthz reported request. Set files=deny: tools/list through AiDevHelpers.MCP.Shim gave 251 tools, the 3 files tools hidden. Set files=request: 254 tools, files tools listed. Restored to allow: policy.json {"categories":{}}, healthz modes empty. A non-tray setpolicy is refused, file unchanged. Not checked: the request prompt behaviour per call.
