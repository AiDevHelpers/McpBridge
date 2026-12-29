using System.ComponentModel;
using AiDevHelpers.Plugins;
using ModelContextProtocol.Server;

namespace PluginFixture;

/// <summary>One plugin whose behavior the tests pick through its settings.</summary>
public sealed class FixturePlugin : IMcpPlugin, IToolProvider, AiDevHelpers.Plugins.Settings.ISettingsContributor
{
    public PluginInfo Info { get; } = new("acme.fixture", "Fixture", new Version(1, 0, 0), "Test fixture.", PluginApiVersion.Current);

    public void Setup(IPluginContext context)
    {
        if (context.Settings.Get<string>("behavior") == "throw")
        {
            throw new InvalidOperationException("boom");
        }

        if (context.Settings.Get<string>("behavior") == "hosted-throw")
        {
            context.AddHostedService<ThrowingWorker>();
        }

        context.AddSingleton<IGreeter, Greeter>();
        context.AddToolType(typeof(FixtureTools));
    }

    public IReadOnlyList<AiDevHelpers.Plugins.Settings.PageDescriptor> GetPages() => [];

    // fixture_danger says None here but [DangerousTool] on the method: the host must take the stricter one.
    public IReadOnlyList<ToolDescriptor> GetTools() =>
    [
        new("fixture_echo", Info.Id, DangerLevel.None, ToolMode.Allow),
        new("fixture_danger", Info.Id, DangerLevel.None, ToolMode.Allow),
        new("fixture_greet", Info.Id, DangerLevel.None, ToolMode.Allow),
    ];
}

public sealed class ThrowingWorker : Microsoft.Extensions.Hosting.IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("no start");

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public interface IGreeter
{
    string Greet(string name);
}

public sealed class Greeter : IGreeter
{
    public string Greet(string name) => "hello " + name;
}

public sealed class FixtureTools
{
    [McpServerTool(Name = "fixture_echo")]
    [Description("Echoes the text.")]
    public static string FixtureEcho(string text) => text;

    [McpServerTool(Name = "fixture_danger")]
    [DangerousTool(DangerLevel.High)]
    public static string FixtureDanger() => "ran";

    [McpServerTool(Name = "fixture_greet")]
    public static string FixtureGreet(IGreeter greeter, string name)
    {
        // The names the host's containment tests use.
        if (name == "hang")
        {
            // Ignores cancellation on purpose, and ends on its own so a test run can finish.
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }

        return name switch
        {
            "crash" => throw new InvalidOperationException("boom"),
            "huge" => new string('x', 100_000),
            _ => greeter.Greet(name),
        };
    }
}
