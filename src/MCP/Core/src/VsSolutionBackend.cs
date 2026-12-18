using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.ProjectHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Creates the solution inside one running Visual Studio instance (the one with no solution open), through its bridge action
/// <c>newSolution</c>. DTE makes and saves the file; the result is checked against the file on disk.
/// </summary>
internal sealed class VsSolutionBackend(IIdeBridge bridge, int pid) : ISolutionBackend
{
    public string Name => "vs";

    public async Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
    {
        var ext = string.Equals(create.Format, "sln", StringComparison.OrdinalIgnoreCase) ? "sln" : "slnx";
        var path = Path.Combine(create.FolderFull, create.Name + "." + ext);
        var json = await bridge.CallRawAsync("newSolution", new { solutionPath = path }, solutionPath: null, ct, ide: "VisualStudio", instancePid: pid);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var ok = root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.True;
        if (!ok)
        {
            var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : Strings.Get("VsSolutionNotCreated");
            return new BackendResult(false, error);
        }

        var created = root.TryGetProperty("result", out var r) && r.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.True;
        return new BackendResult(created, created ? null : Strings.Get("VsSolutionNotWritten"));
    }
}
