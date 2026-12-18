namespace AiDevHelpers.MCP.Core.Services.LogSources;

/// <summary>Routes log-source bridge actions to the running IDE instance through <see cref="IIdeBridge" />.</summary>
internal sealed class IdeLogBridge(IIdeBridge bridge) : IIdeLogBridge
{
    public Task<string> CallAsync(string action, object args, string? solutionPath, CancellationToken ct) =>
        bridge.CallRawAsync(action, args, solutionPath, ct);
}
