using System.IO.Pipelines;
using System.Security.Cryptography;
using AiDevHelpers.Common;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

[Collection(PluginHostingCollection.Name)]
public sealed class PluginContractHostingTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "plugin-contracts-" + Guid.NewGuid().ToString("N"));

    private string Plugins => Path.Combine(temp, "Plugins");

    private string PolicyFile => Path.Combine(temp, "policy.json");

    public void Dispose()
    {
        if (Directory.Exists(temp))
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (UnauthorizedAccessException)
            {
                // A plugin assembly can still be mapped until the next collection.
            }
        }
    }

    private void Add(string name, string tool, string declarations, bool contract)
    {
        var folder = Path.Combine(Plugins, name);
        Directory.CreateDirectory(folder);
        string Copy(string file)
        {
            var target = Path.Combine(folder, file);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "contractfixture", file), target, overwrite: true);
            return $"""File="{file}" Sha256="{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(target)))}" """;
        }

        var listed = contract ? $"<Contract {Copy("Fixture.Contracts.dll")}/>" : string.Empty;
        File.WriteAllText(Path.Combine(folder, "README.md"), "# " + name);
        File.WriteAllText(Path.Combine(folder, "plugin.xml"), $"""
            <Plugin xmlns="urn:aidevhelpers:plugin:1" SchemaVersion="3" Id="acme.{name.ToLowerInvariant()}" Name="{name}" DisplayNameKey="Plugin_Name"
                    Version="1.0.0" ApiVersion="1" Type="Other" IsIdeBased="false">
              <SupportedIdes />
              <Assemblies><Common {Copy("Fixture.Common.dll")}/><Core {Copy($"Fixture.{name}.dll")}/>{listed}</Assemblies>
              <Tools><Tool Name="{tool}" /></Tools>
              <DataEntries />
              {declarations}
              <Settings><Setting Key="behavior" Kind="Text" Title="Behavior" Description="What the fixture does." /></Settings>
            </Plugin>
            """);
    }

    private void Policy(string consumer, string provider)
    {
        Directory.CreateDirectory(temp);
        File.WriteAllText(PolicyFile, "{\"categories\":{\"acme.consumer\":\"" + consumer + "\",\"acme.provider\":\"" + provider + "\"}}");
    }

    private async Task WithBoth(IApprovalChannel tray, TimeSpan timeout, Func<McpClient, PluginSet, Task> body)
    {
        Add("Provider", "provider_ping", """<Provides><Contract Id="fixture.notes" Version="1.1" Assembly="Fixture.Contracts.dll" /></Provides>""", contract: true);
        Add("Consumer", "consumer_read", """<Requires><Contract Id="fixture.notes" Range="1.0" MaxLevel="High" /></Requires>""", contract: false);
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        services.AddSingleton(tray);
        var store = new ToolPolicyStore(PolicyFile);
        services.AddSingleton(store);
        using var set = PluginHosting.Add(services, new PluginHostingOptions(
            Plugins, Path.Combine(temp, "data"), store, new AlwaysTrusted(), ToolRegistry.Default,
            NullLoggerFactory.Instance)
        {
            CallTimeout = timeout,
        });
        var toServer = new Pipe();
        var toClient = new Pipe();
        builder.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using var provider = services.BuildServiceProvider();
        var server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));

        await body(client, set);

        await stop.CancelAsync();
        await Task.WhenAny(running);
    }

    private static async Task<CallToolResult> Read(McpClient client) =>
        await client.CallToolAsync("consumer_read", new Dictionary<string, object?> { ["id"] = "7" });

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    [Fact]
    public async Task AnAllowedPairCallsWithoutAskingAndShowsItsContracts()
    {
        Policy("allow", "allow");
        var tray = new Tray(true);

        await WithBoth(tray, TimeSpan.FromSeconds(10), async (client, set) =>
        {
            Assert.Equal("note 7", Text(await Read(client)));
            Assert.Equal(["fixture.notes"], set.Plugins.Single(p => p.Name == "Provider").Provides);
            Assert.Equal(["fixture.notes"], set.Plugins.Single(p => p.Name == "Consumer").Requires);
        });

        Assert.Empty(tray.Seen);
    }

    [Fact]
    public async Task ADeniedProviderStopsTheCallWithoutBlockingTheConsumer()
    {
        Policy("allow", "allow");
        var tray = new Tray(true);

        await WithBoth(tray, TimeSpan.FromSeconds(10), async (client, set) =>
        {
            Policy("allow", "deny");
            File.SetLastWriteTimeUtc(PolicyFile, DateTime.UtcNow.AddSeconds(5));
            for (var i = 0; i < 4; i++)
            {
                var refused = await Read(client);
                Assert.True(refused.IsError);
                Assert.Contains("did not run", Text(refused), StringComparison.Ordinal);
            }

            Assert.All(set.Plugins, p => Assert.Equal("loaded", p.State));
        });
    }

    [Fact]
    public async Task ARequestingProviderAsksWithASubjectAndTheTimeoutStandsStill()
    {
        Policy("allow", "request");
        var tray = new Tray(true, TimeSpan.FromSeconds(2));

        await WithBoth(tray, TimeSpan.FromSeconds(1), async (client, _) => Assert.Equal("note 7", Text(await Read(client))));

        var asked = Assert.Single(tray.Seen);
        Assert.Contains("acme.consumer", asked.Subject!.Title, StringComparison.Ordinal);
        Assert.Equal("acme.provider", asked.Subject.Source);
        Assert.Contains("\"7\"", asked.Subject.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedPromptStopsTheCall()
    {
        Policy("allow", "request");

        await WithBoth(new Tray(false), TimeSpan.FromSeconds(10), async (client, _) => Assert.True((await Read(client)).IsError));
    }

    private void Unzip(string name, string version)
    {
        System.IO.Compression.ZipFile.ExtractToDirectory(
            Path.Combine(AppContext.BaseDirectory, "samplefixture", $"{name}-{version}.zip"), Path.Combine(Plugins, name));
    }

    private void SamplePolicy(string notes, string report)
    {
        Directory.CreateDirectory(temp);
        File.WriteAllText(PolicyFile, "{\"categories\":{\"aidevhelpers.notes\":\"" + notes + "\",\"aidevhelpers.notesreport\":\"" + report + "\"}}");
    }

    private async Task<PluginStatus[]> WithSamples(IApprovalChannel tray, Func<McpClient, Task> body)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        services.AddSingleton(tray);
        var store = new ToolPolicyStore(PolicyFile);
        services.AddSingleton(store);
        using var set = PluginHosting.Add(services, new PluginHostingOptions(
            Plugins, Path.Combine(temp, "data"), store, new AlwaysTrusted(), ToolRegistry.Default,
            NullLoggerFactory.Instance));
        var toServer = new Pipe();
        var toClient = new Pipe();
        builder.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using var provider = services.BuildServiceProvider();
        var server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));

        await body(client);

        var statuses = set.Plugins.ToArray();
        await stop.CancelAsync();
        await Task.WhenAny(running);
        return statuses;
    }

    private static async Task<CallToolResult> Call(McpClient client, string tool, string? text = null)
    {
        var arguments = new Dictionary<string, object?> { ["reason"] = "test" };
        if (text is not null)
        {
            arguments["text"] = text;
        }

        return await client.CallToolAsync(tool, arguments);
    }

    [Fact]
    public async Task TheSampleReportReadsAndClearsTheNotesWithBothPrompts()
    {
        Unzip("Notes", "1.1.0");
        Unzip("NotesReport", "1.0.0");
        SamplePolicy("allow", "allow");
        var tray = new Tray(true);

        await WithSamples(tray, async client =>
        {
            await Call(client, "notes_add", "first");
            Assert.Contains("first", Text(await Call(client, "notes_report")), StringComparison.Ordinal);

            var cleared = await Call(client, "notes_report_clear");

            Assert.False(cleared.IsError == true, Text(cleared));
            Assert.DoesNotContain("first", Text(await Call(client, "notes_report")), StringComparison.Ordinal);
        });

        Assert.Equal(2, tray.Seen.Count);
        Assert.Contains("first", tray.Seen[1].Subject!.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeniedProviderAtRuntimeStopsTheSampleReport()
    {
        Unzip("Notes", "1.1.0");
        Unzip("NotesReport", "1.0.0");
        SamplePolicy("allow", "allow");

        await WithSamples(new Tray(true), async client =>
        {
            SamplePolicy("deny", "allow");
            File.SetLastWriteTimeUtc(PolicyFile, DateTime.UtcNow.AddSeconds(5));

            var refused = await Call(client, "notes_report");

            Assert.True(refused.IsError);
            Assert.Contains("did not run", Text(refused), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSampleReportIsSkippedWithoutItsProvider(bool installedButDenied)
    {
        if (installedButDenied)
        {
            Unzip("Notes", "1.1.0");
        }

        Unzip("NotesReport", "1.0.0");
        SamplePolicy("deny", "allow");

        var statuses = await WithSamples(new Tray(true), _ => Task.CompletedTask);

        Assert.Equal(nameof(SkipReason.MissingContract), statuses.Single(s => s.Name == "NotesReport").Reason);
    }

    [Theory]
    [InlineData(ToolMode.Deny, ToolMode.Allow, false, false, 0)]
    [InlineData(ToolMode.Allow, ToolMode.Allow, false, true, 0)]
    [InlineData(ToolMode.Request, ToolMode.Allow, false, true, 1)]
    [InlineData(ToolMode.Allow, ToolMode.Allow, true, true, 1)]
    public async Task ALowCallFollowsBothModes(ToolMode caller, ToolMode provider, bool dev, bool approved, int prompts)
    {
        var tray = new Tray(true);
        var gate = new PluginContractGate(id => id == "a" ? caller : provider, _ => dev, () => false);

        using (PluginContractGate.Enter(tray, null, CancellationToken.None))
        {
            Assert.Equal(approved, await gate.ApproveAsync(Request(DangerLevel.Low), CancellationToken.None));
        }

        Assert.Equal(prompts, tray.Seen.Count);
    }

    [Fact]
    public async Task AHighCallAlwaysAsksAndNeedsAToolCallToAskThrough()
    {
        var tray = new Tray(true);
        var gate = new PluginContractGate(_ => ToolMode.Allow, _ => false, () => false);

        Assert.False(await gate.ApproveAsync(Request(DangerLevel.High), CancellationToken.None));
        using (PluginContractGate.Enter(tray, null, CancellationToken.None))
        {
            Assert.True(await gate.ApproveAsync(Request(DangerLevel.High), CancellationToken.None));
            Assert.True(gate.Allow(Request(DangerLevel.High)));
        }

        Assert.Single(tray.Seen);
    }

    [Fact]
    public async Task AStrictPolicyAsksAndACancelledCallRefuses()
    {
        var tray = new Tray(true, TimeSpan.FromSeconds(5));
        var gate = new PluginContractGate(_ => null, _ => false, () => true);
        using var call = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        using (PluginContractGate.Enter(tray, null, call.Token))
        {
            Assert.False(await gate.ApproveAsync(Request(DangerLevel.Low), CancellationToken.None));
        }

        Assert.Single(tray.Seen);
    }

    private static OperationApprovalRequest Request(DangerLevel level) => new("fixture.notes.Delete", "tidy", level, "a", "b");

    private sealed class Tray(bool approve, TimeSpan delay = default) : IApprovalChannel
    {
        public List<ApprovalRequest> Seen { get; } = [];

        public async Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Seen.Add(request);
            await Task.Delay(delay, ct);
            return new ApprovalReply(request.Nonce, request.ArgumentsHash, approve);
        }
    }

    private sealed class AlwaysTrusted : IPluginTrustStore
    {
        public bool IsTrusted(DiscoveredPlugin plugin) => true;
    }
}
