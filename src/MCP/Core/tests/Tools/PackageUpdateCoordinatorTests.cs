using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.PackageHelper;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class PackageUpdateCoordinatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("coord").FullName;
    private readonly string _solution;
    private readonly List<VsInstance> _running = [];
    private readonly List<string> _adds = [];
    private readonly FakeBridge _bridge;
    private int _opens;
    private bool _openWorks = true;

    public PackageUpdateCoordinatorTests()
    {
        _solution = Path.Combine(_root, "App.slnx");
        File.WriteAllText(_solution, "<Solution />");
        _bridge = new FakeBridge(_running);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class FakeBridge(List<VsInstance> running) : IIdeBridge
    {
        public List<(string Action, string? Ide, int? Pid, string Args)> Calls { get; } = [];
        public string Reply { get; set; } = "{\"ok\":true,\"result\":{\"results\":[{\"ok\":true,\"error\":null}]}}";

        public Task<string> CallRawAsync(string action, object args, string? solutionPath, CancellationToken ct, string? ide = null, int? instancePid = null)
        {
            Calls.Add((action, ide, instancePid, JsonSerializer.Serialize(args)));
            return Task.FromResult(Reply);
        }

        public string ListInstancesJson() => "[]";

        public IReadOnlyList<VsInstance> ListRunning() => running;

        public VsInstance? FindBySolution(string solutionPath) => running.FirstOrDefault();
    }

    private sealed class Runner(List<string> adds) : IPackageRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            if (arguments[0] == "add")
            {
                adds.Add(arguments[3]);
                return Task.FromResult((0, string.Empty));
            }

            var project = JsonSerializer.Serialize(Path.Combine(workingDirectory, "A.csproj"));
            return Task.FromResult((0, $$"""
                {
                "projects":[{"path":{{project}},"frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"Lib","resolvedVersion":"1.0.0","latestVersion":"2.0.0"}]}]}]}
                """));
        }
    }

    private sealed class NoSupport : IPackageSupport
    {
        public Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private VsInstance Instance(int pid, string ide) => new(pid, "pipe" + pid, _solution, DateTime.UtcNow, ide, []);

    private PackageUpdateCoordinator Coordinator() => new(
        new PackageApplyService(new Runner(_adds), new NoSupport()),
        _bridge,
        (_, _) =>
        {
            _opens++;
            if (_openWorks)
            {
                _running.Add(Instance(7, "VisualStudio"));
            }

            return Task.FromResult(_openWorks ? "{\"ok\":true}" : "{\"ok\":false,\"error\":\"no devenv\"}");
        });

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private async Task<string> PlanAsync(PackageUpdateCoordinator coordinator, string? ide = null)
    {
        var plan = Parse(await coordinator.PlanAsync(_root, new PackagePlanOptions(), ide, CancellationToken.None));
        Assert.True(plan.GetProperty("ok").GetBoolean());
        return plan.GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task A_plan_edits_nothing_and_an_unknown_ide_is_refused()
    {
        var coordinator = Coordinator();
        await PlanAsync(coordinator);
        Assert.Equal(0, _opens);
        Assert.Empty(_bridge.Calls);
        Assert.False(Parse(await coordinator.PlanAsync(_root, new PackagePlanOptions(), "Emacs", CancellationToken.None)).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task With_no_instance_Visual_Studio_is_opened_and_updates_go_to_it()
    {
        _running.Add(Instance(3, "VsCode"));
        var coordinator = Coordinator();
        var result = Parse(await coordinator.ConfirmAsync(await PlanAsync(coordinator), CancellationToken.None));
        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal(1, _opens);
        var call = Assert.Single(_bridge.Calls);
        Assert.Equal(("packageUpdate", "VisualStudio", 7), (call.Action, call.Ide, call.Pid));
        Assert.Contains("\"version\":\"2.0.0\"", call.Args);
        Assert.Empty(_adds);
    }

    [Fact]
    public async Task When_Visual_Studio_cannot_open_nothing_is_changed()
    {
        _openWorks = false;
        var coordinator = Coordinator();
        var result = Parse(await coordinator.ConfirmAsync(await PlanAsync(coordinator), CancellationToken.None));
        Assert.Contains("no devenv", result.GetProperty("error").GetString());
        Assert.Empty(_bridge.Calls);
        Assert.Empty(_adds);
    }

    [Fact]
    public async Task Two_instances_with_the_solution_are_refused()
    {
        _running.Add(Instance(1, "VisualStudio"));
        _running.Add(Instance(2, "VisualStudio"));
        var coordinator = Coordinator();
        var result = Parse(await coordinator.ConfirmAsync(await PlanAsync(coordinator), CancellationToken.None));
        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Contains("1, 2", result.GetProperty("error").GetString());
        Assert.Empty(_bridge.Calls);
    }

    [Fact]
    public async Task A_bridge_error_is_reported_per_item()
    {
        _running.Add(Instance(1, "VisualStudio"));
        _bridge.Reply = "{\"ok\":false,\"error\":\"dialog open\"}";
        var coordinator = Coordinator();
        var result = Parse(await coordinator.ConfirmAsync(await PlanAsync(coordinator), CancellationToken.None));
        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Equal("dialog open", result.GetProperty("results")[0].GetProperty("error").GetString());
    }

    [Fact]
    public async Task VS_Code_runs_dotnet_and_never_opens_Visual_Studio()
    {
        var coordinator = Coordinator();
        Assert.True(Parse(await coordinator.ConfirmAsync(await PlanAsync(coordinator, "VsCode"), CancellationToken.None)).GetProperty("ok").GetBoolean());
        Assert.Equal(["Lib"], _adds);
        Assert.Equal(0, _opens);
        Assert.Empty(_bridge.Calls);
    }

    [Fact]
    public async Task The_repo_preference_is_read_from_the_root_and_the_argument_wins()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".claude"));
        File.WriteAllText(Path.Combine(_root, ".claude", "aidevhelpers.json"), "{\"preferredIde\":\"VsCode\"}");
        var coordinator = Coordinator();
        await coordinator.ConfirmAsync(await PlanAsync(coordinator), CancellationToken.None);
        Assert.Equal(0, _opens);
        await coordinator.ConfirmAsync(await PlanAsync(coordinator, "VisualStudio"), CancellationToken.None);
        Assert.Equal(1, _opens);
    }
}
