using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core;

/// <summary>The unsaved text of the files an IDE has open, so the index can answer from what the developer is editing.</summary>
internal interface IBufferSource
{
    /// <summary>Dirty buffers of the solution (full path and text); empty when no IDE has it open or none is dirty.</summary>
    IReadOnlyList<(string Path, string Text)> GetDirty(string solutionPath);
}

/// <summary>
/// Pulls <c>dirtyDocuments</c> from every running Visual Studio and VS Code instance that has the solution open. A failed or silent
/// instance contributes nothing, so a query never waits on the IDE for more than the call timeout.
/// </summary>
internal sealed class VsBridgeBufferSource : IBufferSource
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);
    private static readonly string[] Ides = ["VisualStudio", "VsCode"];

    private readonly Func<IReadOnlyList<VsInstance>> _instances;
    private readonly Func<string, string, string> _send;

    public VsBridgeBufferSource(IIdeBridge bridge)
        : this(bridge.ListRunning, (solutionPath, ide) => SendThroughBridge(bridge, solutionPath, ide))
    {
    }

    /// <param name="instances">The running IDE instances.</param>
    /// <param name="send">Takes the solution path and the IDE name, returns the router's reply JSON.</param>
    internal VsBridgeBufferSource(Func<IReadOnlyList<VsInstance>> instances, Func<string, string, string> send)
    {
        _instances = instances;
        _send = send;
    }

    public IReadOnlyList<(string Path, string Text)> GetDirty(string solutionPath)
    {
        var full = Path.GetFullPath(solutionPath);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ide in Ides)
        {
            var open = _instances().Any(i =>
                string.Equals(i.Ide, ide, StringComparison.OrdinalIgnoreCase)
                && i.SolutionPath is not null
                && string.Equals(Path.GetFullPath(i.SolutionPath), full, StringComparison.OrdinalIgnoreCase));
            if (!open)
                continue;

            try
            {
                using var reply = JsonDocument.Parse(_send(full, ide));
                var root = reply.RootElement;
                if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean() || !root.TryGetProperty("result", out var body) || !body.TryGetProperty("documents", out var documents))
                    continue;

                foreach (var document in documents.EnumerateArray())
                {
                    var file = document.GetProperty("file").GetString();
                    var text = document.GetProperty("text").GetString();
                    if (file is not null && text is not null)
                        result[Path.GetFullPath(file)] = text;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IOException or OperationCanceledException)
            {
                // An IDE that cannot answer leaves the index on what is on disk.
            }
        }

        return result.Select(p => (p.Key, p.Value)).ToList();
    }

    private static string SendThroughBridge(IIdeBridge bridge, string solutionPath, string ide)
    {
        using var timeout = new CancellationTokenSource(CallTimeout);
        return bridge.CallRawAsync("dirtyDocuments", new { }, solutionPath, timeout.Token, ide).GetAwaiter().GetResult();
    }
}
