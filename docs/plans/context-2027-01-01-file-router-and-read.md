## goal 2027-01-01 22:24
McpBridge's AiDevHelpers server gets a file-type router for file_edit and a new file_read tool over HTTP. The router sends each file to a registered per-type helper, falls back to the current text editor, and keeps IDE routing for .NET files. file_read returns a whole-file sha256 and a line range with a prompt for roots outside the locked repo. Newline-aware matching is added last. Units run in order in worktree F:\source\McpBridge-wt\file-router-and-read on branch feat/file-router-and-read from wip.

