using System.Text.Json;
using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>One call a test made through <see cref="FakeIdeBridge" />.</summary>
internal sealed record FakeBridgeCall(string? Ide, string Action, string Args, string? SolutionPath, int? Pid);

/// <summary>A scripted <see cref="IIdeBridge" />: records every call and answers with the JSON the test supplies.</summary>
internal sealed class FakeIdeBridge(Func<string, string?, string>? respond = null) : IIdeBridge
{
    public List<FakeBridgeCall> Calls { get; } = [];

    public List<VsInstance> Instances { get; } = [];

    public string InstancesJson { get; set; } = "{\"ok\":true,\"instances\":[]}";

    public Task<string> CallRawAsync(string action, object args, string? solutionPath, CancellationToken ct, string? ide = null, int? instancePid = null)
    {
        Calls.Add(new FakeBridgeCall(ide, action, JsonSerializer.Serialize(args), solutionPath, instancePid));
        return Task.FromResult((respond ?? ((_, _) => "{\"ok\":true}"))(action, ide));
    }

    public string ListInstancesJson() => InstancesJson;

    public IReadOnlyList<VsInstance> ListRunning() => Instances;

    public VsInstance? FindBySolution(string solutionPath) =>
        Instances.FirstOrDefault(i => string.Equals(i.SolutionPath, solutionPath, StringComparison.OrdinalIgnoreCase));
}
