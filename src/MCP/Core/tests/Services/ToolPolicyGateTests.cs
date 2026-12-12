using System.IO.Pipelines;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ToolPolicyGateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tool-policy-gate-tests", Guid.NewGuid().ToString("N"));

    public ToolPolicyGateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeChannel(bool approve) : IApprovalChannel
    {
        public int Asked { get; private set; }

        public Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult<ApprovalReply?>(new ApprovalReply(request.Nonce, request.ArgumentsHash, approve));
        }
    }

    [Fact]
    public void Deny_refuses_and_names_the_category()
    {
        var policy = ParsePolicy("""{"categories":{"build-test":"deny"}}""");

        var result = ToolPolicyGate.Evaluate(policy, "ide_build", hasApprovalChannel: true);

        Assert.Equal(GateOutcome.Refuse, result.Outcome);
        Assert.Contains("build-test", result.Message);
    }

    [Fact]
    public void Request_prompts_when_there_is_a_tray()
    {
        var policy = ParsePolicy("""{"categories":{"ide-read":"request"}}""");

        Assert.Equal(GateOutcome.Prompt, ToolPolicyGate.Evaluate(policy, "ide_list_documents", hasApprovalChannel: true).Outcome);
    }

    [Fact]
    public void Request_without_a_tray_refuses_instead_of_running_unasked()
    {
        var policy = ParsePolicy("""{"categories":{"ide-read":"request"}}""");

        var result = ToolPolicyGate.Evaluate(policy, "ide_list_documents", hasApprovalChannel: false);

        Assert.Equal(GateOutcome.Refuse, result.Outcome);
    }

    [Fact]
    public void Allow_continues_to_the_existing_rules()
    {
        Assert.Equal(GateOutcome.Continue, ToolPolicyGate.Evaluate(ToolPolicy.Defaults, "script_run", hasApprovalChannel: true).Outcome);
    }

    [Fact]
    public void The_defaults_keep_every_registered_tool_running()
    {
        Assert.All(ToolCatalog.Names, name => Assert.Equal(GateOutcome.Continue, ToolPolicyGate.Evaluate(ToolPolicy.Defaults, name, hasApprovalChannel: false).Outcome));
    }

    [Fact]
    public void HideDenied_removes_only_the_denied_categorys_tools()
    {
        var policy = ParsePolicy("""{"categories":{"build-test":"deny"}}""");
        var result = new ListToolsResult
        {
            Tools = [new Tool { Name = "ide_build" }, new Tool { Name = "ide_list_documents" }, new Tool { Name = "ide_run_tests" }],
        };

        ToolPolicyFilter.HideDenied(result, policy);

        Assert.Equal(["ide_list_documents"], result.Tools.Select(t => t.Name));
    }

    /// <summary>A real server and client over pipes, with the policy filter in front of the real IDE tools.</summary>
    private async Task<(McpClient Client, FakeChannel? Channel)> StartAsync(string policyJson, bool withChannel, bool approve = false)
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, policyJson);
        var channel = withChannel ? new FakeChannel(approve) : null;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<IdeToolsOptions>();
        services.AddSingleton(new ToolPolicyStore(path));
        if (channel is not null)
        {
            services.AddSingleton<IApprovalChannel>(channel);
        }

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        services.AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithRequestFilters(filters => filters.AddListToolsFilter(next => async (context, ct) =>
            {
                var result = await next(context, ct);
                ToolPolicyFilter.HideDenied(result, context.Services!.GetRequiredService<ToolPolicyStore>().Current());
                return result;
            }))
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
                var (stop, _) = await ToolPolicyFilter.CheckAsync(context, ct);
                return stop ?? await next(context, ct);
            }))
            .WithTools<IdeTools>();

        var provider = services.BuildServiceProvider();
        var server = provider.GetRequiredService<McpServer>();
        _ = server.RunAsync();
        var client = await McpClient.CreateAsync(new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()));
        return (client, channel);
    }

    private static ToolPolicy ParsePolicy(string json)
    {
        Assert.True(ToolPolicy.TryParse(json, out var policy, out _));
        return policy!;
    }

    [Fact(Timeout = 60000)]
    public async Task A_denied_tool_is_hidden_and_a_direct_call_is_refused()
    {
        var (client, _) = await StartAsync("""{"categories":{"build-test":"deny"}}""", withChannel: true);

        var tools = await client.ListToolsAsync();
        var call = await client.CallToolAsync("ide_build", new Dictionary<string, object?>());

        Assert.DoesNotContain(tools, t => t.Name == "ide_build");
        Assert.Contains(tools, t => t.Name == "ide_list_documents");
        Assert.True(call.IsError);
    }

    [Fact(Timeout = 60000)]
    public async Task A_requested_tool_asks_the_tray_and_a_no_stops_the_call()
    {
        var (client, channel) = await StartAsync("""{"categories":{"ide-read":"request"}}""", withChannel: true, approve: false);

        var call = await client.CallToolAsync("ide_list_documents", new Dictionary<string, object?> { ["reason"] = "list open documents" });

        Assert.True(call.IsError);
        Assert.Equal(1, channel!.Asked);
    }

    [Fact(Timeout = 60000)]
    public async Task A_requested_tool_with_no_tray_is_refused()
    {
        var (client, _) = await StartAsync("""{"categories":{"ide-read":"request"}}""", withChannel: false);

        var call = await client.CallToolAsync("ide_list_documents", new Dictionary<string, object?>());

        Assert.True(call.IsError);
    }
}
