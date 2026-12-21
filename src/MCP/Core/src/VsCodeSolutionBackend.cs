using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.ProjectHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Creates the solution with dotnet, then opens its folder in one running VS Code instance through the bridge action
/// <c>newSolution</c>. VS Code has no solution API, so the file comes from dotnet and VS Code only opens the folder.
/// </summary>
internal sealed class VsCodeSolutionBackend(IIdeBridge bridge, int pid, ISolutionBackend dotnet) : ISolutionBackend
{
    public string Name => "vscode";

    public async Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
    {
        var made = await dotnet.CreateAsync(create, ct);
        if (!made.Success)
        {
            return made;
        }

        var ext = string.Equals(create.Format, "sln", StringComparison.OrdinalIgnoreCase) ? "sln" : "slnx";
        var path = Path.Combine(create.FolderFull, create.Name + "." + ext);
        var json = await bridge.CallRawAsync("newSolution", new { solutionPath = path }, solutionPath: null, ct, ide: "VsCode", instancePid: pid);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var ok = root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.True;
        if (!ok)
        {
            var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : Strings.Get("VsCodeSolutionNotOpened");
            return new BackendResult(false, error);
        }

        return new BackendResult(true, null);
    }
}
