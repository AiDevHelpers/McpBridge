using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.MCP.Core.Services;
using VsInstance = AiDevHelpers.IdeHelpers.Core.VsInstance;
using AiDevHelpers.MCP.Core.Tests.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>A preferred IDE that is not running is launched at confirm, then creates the solution.</summary>
public sealed class SolutionNewLaunchTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("solnew-launch").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class FakeStarter(FakeIdeBridge bridge, string? vsError = null) : ISolutionIdeStarter
    {
        public int VsStarts { get; private set; }

        public List<string> CodeFolders { get; } = [];

        public (int? Pid, string? Error) StartEmptyVisualStudio(string solutionPath)
        {
            VsStarts++;
            if (vsError is not null)
            {
                return (null, vsError);
            }

            bridge.Instances.Add(new VsInstance(42, "pipe42", null, DateTime.UtcNow, "VisualStudio", []));
            return (42, null);
        }

        public string? OpenFolderInVsCode(string folder)
        {
            CodeFolders.Add(folder);
            return null;
        }
    }

    private static ProjectTools Tools(FakeIdeBridge bridge, FakeStarter starter) =>
        new(bridge, starter, _ => true, TimeSpan.FromSeconds(2));

    private async Task<JsonElement> Plan(ProjectTools tools, string backend) =>
        JsonDocument.Parse(await tools.SolutionNewPlan(_root, "Launched", null, "sln", "slnx", backend)).RootElement;

    [Fact]
    public async Task Vs_WithNoInstance_IsLaunchedAtConfirmAndCreatesTheSolution()
    {
        var bridge = new FakeIdeBridge((action, _) =>
        {
            File.WriteAllText(Path.Combine(_root, "Launched.slnx"), "<Solution />");
            return "{\"ok\":true,\"result\":{\"created\":true}}";
        });
        var starter = new FakeStarter(bridge);
        var tools = Tools(bridge, starter);

        var plan = await Plan(tools, "vs");

        Assert.True(plan.GetProperty("ok").GetBoolean(), plan.ToString());
        Assert.Equal(0, starter.VsStarts);
        Assert.NotEmpty(plan.GetProperty("notes").EnumerateArray());

        var confirm = await tools.SolutionNewConfirm(_root, plan.GetProperty("token").GetString()!);

        Assert.Contains("\"ok\":true", confirm, StringComparison.Ordinal);
        Assert.Equal(1, starter.VsStarts);
        Assert.Equal(42, Assert.Single(bridge.Calls).Pid);
    }

    [Fact]
    public async Task Vs_ThatCannotStart_WritesNothing()
    {
        var bridge = new FakeIdeBridge();
        var starter = new FakeStarter(bridge, vsError: "no devenv");
        var tools = Tools(bridge, starter);
        var plan = await Plan(tools, "vs");

        var confirm = await tools.SolutionNewConfirm(_root, plan.GetProperty("token").GetString()!);

        Assert.Contains("no devenv", confirm, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "Launched.slnx")));
        Assert.Empty(bridge.Calls);
    }

    [Fact]
    public async Task Vs_WithABadToken_StartsNothing()
    {
        var bridge = new FakeIdeBridge();
        var starter = new FakeStarter(bridge);

        await Tools(bridge, starter).SolutionNewConfirm(_root, "nope");

        Assert.Equal(0, starter.VsStarts);
    }

    [Fact]
    public async Task VsCode_WithNoInstance_CreatesWithDotnetAndOpensTheFolder()
    {
        var bridge = new FakeIdeBridge();
        var starter = new FakeStarter(bridge);
        var tools = Tools(bridge, starter);
        var plan = await Plan(tools, "vscode");
        Assert.True(plan.GetProperty("ok").GetBoolean(), plan.ToString());

        var confirm = await tools.SolutionNewConfirm(_root, plan.GetProperty("token").GetString()!);

        Assert.Contains("\"ok\":true", confirm, StringComparison.Ordinal);
        Assert.Equal(Path.GetFullPath(_root), Path.GetFullPath(Assert.Single(starter.CodeFolders)));
        Assert.Empty(bridge.Calls);
    }
}
