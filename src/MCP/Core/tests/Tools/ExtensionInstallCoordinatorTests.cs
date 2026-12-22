using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.ExtensionsHelper;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class ExtensionInstallCoordinatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("extcoord").FullName;
    private readonly List<VsInstance> _running = [];
    private readonly FakeBridge _bridge;
    private readonly ExtensionsService _service;
    private int _solutionOpens;
    private int _emptyStarts;

    public ExtensionInstallCoordinatorTests()
    {
        File.WriteAllText(Path.Combine(_root, "App.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(_root, "tool.vsix"), "x");
        _bridge = new FakeBridge(_running);
        _service = new ExtensionsService(new ProcessCommandRunner(), new HttpMarketplaceClient(new HttpClient()), _root);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class FakeBridge(List<VsInstance> running) : IIdeBridge
    {
        public List<(string Action, int? Pid)> Calls { get; } = [];

        public Task<string> CallRawAsync(string action, object args, string? solutionPath, CancellationToken ct, string? ide = null, int? instancePid = null)
        {
            Calls.Add((action, instancePid));
            return Task.FromResult("{\"ok\":true,\"result\":{\"ok\":true,\"pending\":true,\"restartRequired\":true,\"error\":null}}");
        }

        public string ListInstancesJson() => "[]";

        public IReadOnlyList<VsInstance> ListRunning() => running;

        public VsInstance? FindBySolution(string solutionPath) => null;
    }

    private VsInstance Instance(int pid, string ide = "VisualStudio") => new(pid, "pipe" + pid, null, DateTime.UtcNow, ide, []);

    private ExtensionInstallCoordinator Coordinator() => new(
        _service,
        _bridge,
        (_, _) =>
        {
            _solutionOpens++;
            _running.Add(Instance(5));
            return Task.FromResult("{\"ok\":true}");
        },
        _ =>
        {
            _emptyStarts++;
            _running.Add(Instance(6));
            return Task.FromResult<string?>(null);
        },
        (_, _) => Task.CompletedTask);

    private async Task<string> TokenAsync() => (await _service.PlanAddAsync(ExtensionIde.VisualStudio, Path.Combine(_root, "tool.vsix"))).Token;

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task With_no_instance_and_a_root_the_solution_is_opened()
    {
        var result = Parse(await Coordinator().ConfirmAsync(await TokenAsync(), _root, null, CancellationToken.None));
        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.True(result.GetProperty("pending").GetBoolean());
        Assert.Equal((1, 0), (_solutionOpens, _emptyStarts));
        Assert.Equal(("extensionInstall", 5), Assert.Single(_bridge.Calls));
    }

    [Fact]
    public async Task With_no_instance_and_no_root_Visual_Studio_starts_empty()
    {
        _running.Add(Instance(2, "VsCode"));
        var result = Parse(await Coordinator().ConfirmAsync(await TokenAsync(), null, null, CancellationToken.None));
        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal((0, 1), (_solutionOpens, _emptyStarts));
        Assert.Equal(("extensionInstall", 6), Assert.Single(_bridge.Calls));
    }

    [Fact]
    public async Task Several_instances_need_a_pid_and_the_token_survives()
    {
        _running.Add(Instance(1));
        _running.Add(Instance(2));
        var coordinator = Coordinator();
        var token = await TokenAsync();
        var refused = Parse(await coordinator.ConfirmAsync(token, null, null, CancellationToken.None));
        Assert.Contains("1, 2", refused.GetProperty("error").GetString());
        Assert.False(Parse(await coordinator.ConfirmAsync(token, null, 9, CancellationToken.None)).GetProperty("ok").GetBoolean());
        Assert.Empty(_bridge.Calls);
        Assert.True(Parse(await coordinator.ConfirmAsync(token, null, 2, CancellationToken.None)).GetProperty("ok").GetBoolean());
        Assert.Equal(("extensionInstall", 2), Assert.Single(_bridge.Calls));
    }

    [Fact]
    public async Task An_unknown_token_opens_nothing()
    {
        Assert.False(Parse(await Coordinator().ConfirmAsync("nope", _root, null, CancellationToken.None)).GetProperty("ok").GetBoolean());
        Assert.Equal((0, 0), (_solutionOpens, _emptyStarts));
    }
}
