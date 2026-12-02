using AiDevHelpers.Updates;

namespace AiDevHelpers.Host;

/// <summary>
/// Holds the tray down while an update applies: the watchdog does not relaunch it. Separate from <see cref="McpHold"/>, which
/// stops MCP.Http, so a tray hold never stops MCP.Http and an MCP hold never stops the tray.
/// </summary>
public sealed class TrayHold
{
    private readonly object _lock = new();
    private bool _held;

    public bool IsHeld
    {
        get
        {
            lock (_lock)
            {
                return _held;
            }
        }
    }

    public void Hold()
    {
        lock (_lock)
        {
            _held = true;
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            _held = false;
        }
    }
}

/// <summary>The update's process control: holds MCP.Http as before, and holds the tray too, so the watchdog stands down while an update replaces the tray.</summary>
public sealed class UpdateHold(IMcpProcessControl mcp, TrayHold tray) : IMcpProcessControl
{
    public void Hold()
    {
        mcp.Hold();
        tray.Hold();
    }

    public void Release()
    {
        tray.Release();
        mcp.Release();
    }

    public Task<bool> WaitUntilStoppedAsync(TimeSpan timeout, CancellationToken ct) => mcp.WaitUntilStoppedAsync(timeout, ct);
}
