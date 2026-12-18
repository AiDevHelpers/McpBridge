using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.CodeIndexHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Symbol keys from a Visual Studio instance that has the solution open: the compiler's documentation comment IDs, read through
/// the bridge. With no such instance it answers null and the index keeps the keys it builds from syntax. A failed call throws, so
/// the index stops asking for the rest of the run instead of waiting on a silent instance for every file.
/// </summary>
internal sealed class VsBridgeKeySource : ISymbolKeySource
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);

    private readonly Func<IReadOnlyList<VsInstance>> _instances;
    private readonly Func<string, string, string> _send;

    public VsBridgeKeySource(IIdeBridge bridge)
        : this(bridge.ListRunning, (solutionPath, file) => SendThroughBridge(bridge, solutionPath, file))
    {
    }

    /// <param name="instances">The running IDE instances.</param>
    /// <param name="send">Takes the solution path and the file, returns the router's reply JSON.</param>
    internal VsBridgeKeySource(Func<IReadOnlyList<VsInstance>> instances, Func<string, string, string> send)
    {
        _instances = instances;
        _send = send;
    }

    public IReadOnlyList<SymbolKeyHint>? GetKeys(string solutionPath, string filePath)
    {
        var full = Path.GetFullPath(solutionPath);
        var open = _instances().Any(i =>
            string.Equals(i.Ide, "VisualStudio", StringComparison.OrdinalIgnoreCase)
            && i.SolutionPath is not null
            && string.Equals(Path.GetFullPath(i.SolutionPath), full, StringComparison.OrdinalIgnoreCase));
        if (!open)
            return null;

        using var reply = JsonDocument.Parse(_send(full, filePath));
        var root = reply.RootElement;
        if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            var error = root.TryGetProperty("error", out var message) ? message.GetString() : null;
            throw new InvalidOperationException(error ?? Strings.Get("BridgeKeysFailed"));
        }

        if (!root.TryGetProperty("result", out var result) || !result.TryGetProperty("files", out var files))
            return null;

        foreach (var entry in files.EnumerateArray())
        {
            if (!string.Equals(entry.GetProperty("file").GetString(), filePath, StringComparison.OrdinalIgnoreCase))
                continue;

            return entry.GetProperty("keys").EnumerateArray()
                .Select(k => new SymbolKeyHint(k.GetProperty("key").GetString()!, k.GetProperty("name").GetString()!, k.GetProperty("line").GetInt32()))
                .ToList();
        }

        return null;
    }

    private static string SendThroughBridge(IIdeBridge bridge, string solutionPath, string file)
    {
        using var timeout = new CancellationTokenSource(CallTimeout);
        return bridge.CallRawAsync("symbolKeys", new { files = new[] { file } }, solutionPath, timeout.Token, "VisualStudio").GetAwaiter().GetResult();
    }
}
