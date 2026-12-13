namespace AiDevHelpers.MCP.Core.ProviderConfig;

/// <summary>An AI client that can be pointed at this server's MCP endpoint.</summary>
internal enum ProviderType
{
    /// <summary>GitHub Copilot Chat in VS Code. Config: %APPDATA%\Code\User\mcp.json, root key "servers".</summary>
    VsCodeCopilot,

    /// <summary>Claude Desktop and Cowork. Config: %APPDATA%\Claude\claude_desktop_config.json.</summary>
    ClaudeDesktop,

    /// <summary>Claude Code CLI. Config: ~/.claude.json, root key "mcpServers".</summary>
    ClaudeCode,

    /// <summary>Continue extension. Config: ~/.continue/mcpServers/aidevhelpers.yaml (its own file).</summary>
    Continue,

    /// <summary>Cursor editor. Config: ~/.cursor/mcp.json, root key "mcpServers".</summary>
    Cursor,

    /// <summary>Cline VS Code extension. Config in VS Code's global storage, root key "mcpServers".</summary>
    Cline,

    /// <summary>Sixth AI VS Code extension. Config in VS Code's global storage, root key "mcpServers".</summary>
    Sixth,
}
