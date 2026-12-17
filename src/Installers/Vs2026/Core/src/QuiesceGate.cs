namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>
/// Whether the MCP server has asked this instance to stop taking actions. The server sets it with quiesce before it stops or restarts,
/// and clears it with resume when a server takes the instance over again. Without the clear, a quiesced instance refuses every action
/// until Visual Studio restarts.
/// </summary>
public sealed class QuiesceGate
{
    private volatile bool _quiesced;

    public bool IsQuiesced => _quiesced;

    public void Quiesce() => _quiesced = true;

    public void Resume() => _quiesced = false;
}
