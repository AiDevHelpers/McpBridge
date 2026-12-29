using Xunit;
using System.IO.Pipelines;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using AiDevHelpers.Common;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>Plugin tools go into the shared registry here, so this runs alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PluginHostingCollection
{
    public const string Name = "plugin hosting";
}

[Collection(PluginHostingCollection.Name)]
public sealed class PluginHostingTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "plugin-hosting-" + Guid.NewGuid().ToString("N"));

    private string Plugins => Path.Combine(temp, "Plugins");

    private string PolicyFile => Path.Combine(temp, "policy.json");

    public void Dispose()
    {
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private void AddFixture()
    {
        var folder = Path.Combine(Plugins, "Fixture");
        Directory.CreateDirectory(folder);
        string Copy(string name)
        {
            var target = Path.Combine(folder, name);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "pluginfixture", name), target, overwrite: true);
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(target)));
        }

        var common = Copy("Fixture.Common.dll");
        var core = Copy("PluginFixture.dll");
        File.WriteAllText(Path.Combine(folder, "README.md"), "# Fixture");
        File.WriteAllText(Path.Combine(folder, "plugin.xml"), $"""
            <Plugin xmlns="urn:aidevhelpers:plugin:1" SchemaVersion="3" Id="acme.fixture" Name="Fixture" DisplayNameKey="Plugin_Name"
                    Version="1.0.0" ApiVersion="1" Type="Other" IsIdeBased="false">
              <SupportedIdes />
              <Assemblies><Common File="Fixture.Common.dll" Sha256="{common}" /><Core File="PluginFixture.dll" Sha256="{core}" /></Assemblies>
              <Tools><Tool Name="fixture_echo" /><Tool Name="fixture_danger" /><Tool Name="fixture_greet" /></Tools>
              <DataEntries />
              <Settings><Setting Key="behavior" Kind="Text" Title="Behavior" Description="What the fixture does." /><Setting Key="flag" Kind="Toggle" Title="Flag" Description="On or off." /></Settings>
            </Plugin>
            """);
    }

    private void Policy(string? mode) =>
        File.WriteAllText(PolicyFile, mode is null ? "{}" : "{\"categories\":{\"acme.fixture\":\"" + mode + "\"}}");

    private PluginSet Add(IServiceCollection services, ToolRegistry registry, ToolPolicyStore? store = null, IPluginTrustStore? trust = null, bool safeMode = false, string behavior = "", IPluginValueSource? values = null) =>
        PluginHosting.Add(services, new PluginHostingOptions(
            Plugins,
            Path.Combine(temp, "data"),
            store ?? new ToolPolicyStore(PolicyFile),
            trust ?? new AlwaysTrusted(),
            registry,
            NullLoggerFactory.Instance)
        {
            Values = values ?? new BehaviorValues(behavior),
            SafeMode = safeMode,
        });

    [Fact]
    public void AnAllowedPluginRegistersItsToolsWithTheStricterLevel()
    {
        AddFixture();
        Policy("allow");
        var registry = new ToolRegistry([]);

        using var set = Add(new ServiceCollection(), registry);

        Assert.Equal("loaded", Assert.Single(set.Plugins).State);
        Assert.Equal("acme.fixture", registry.Find("fixture_echo")!.Category);
        Assert.True(registry.Find("fixture_echo")!.IsPlugin);
        Assert.Equal(DangerLevel.High, registry.Find("fixture_danger")!.Level);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("deny")]
    public void APluginWithoutAnAllowingEntryIsNotLoaded(string? mode)
    {
        AddFixture();
        Policy(mode);
        var registry = new ToolRegistry([]);
        var services = new ServiceCollection();

        using var set = Add(services, registry);

        Assert.Equal(nameof(SkipReason.DeniedByPolicy), Assert.Single(set.Plugins).Reason);
        Assert.Empty(registry.All);
        Assert.Empty(services);
    }

    [Theory]
    [InlineData(false, "", nameof(SkipReason.NotTrusted))]
    [InlineData(true, "throw", nameof(SkipReason.SetupFailed))]
    public void AnUntrustedOrFailingPluginIsSkipped(bool trusted, string behavior, string reason)
    {
        AddFixture();
        Policy("allow");
        var registry = new ToolRegistry([]);

        using var set = Add(new ServiceCollection(), registry, trust: trusted ? null : new HostPluginTrust(_ => false, PluginStoreData.Empty), behavior: behavior);

        Assert.Equal(reason, Assert.Single(set.Plugins).Reason);
        Assert.Empty(registry.All);
    }

    [Fact]
    public void AStoredValueItsSettingCannotHoldIsShownByKeyAndTheFileStays()
    {
        AddFixture();
        Policy("allow");
        var file = Path.Combine(temp, "settings.json");
        const string content = """{"plugins":{"acme.fixture":{"flag":"hunter2"}}}""";
        File.WriteAllText(file, content);
        using var values = new StoredPluginValues(new PluginSettingsStore(file, Path.Combine(temp, "audit.log")), _ => true, TimeSpan.FromMinutes(1));

        using var set = Add(new ServiceCollection(), new ToolRegistry([]), values: values);

        var status = Assert.Single(set.Plugins);
        Assert.Equal("loaded", status.State);
        Assert.Equal(new PluginError("PLG300", "acme.fixture", "flag"), Assert.Single(status.Errors));
        Assert.Equal(content, File.ReadAllText(file));
    }

    [Fact]
    public void AHostedServiceThatFailsIsShownAndTheToolsStay()
    {
        AddFixture();
        Policy("allow");
        var registry = new ToolRegistry([]);

        using var set = Add(new ServiceCollection(), registry, behavior: "hosted-throw");

        var status = Assert.Single(set.Plugins);
        Assert.Equal("loaded", status.State);
        Assert.Equal(new PluginError("PLG310", "acme.fixture", "ThrowingWorker"), Assert.Single(status.Errors));
        Assert.NotNull(registry.Find("fixture_echo"));
    }

    [Fact]
    public void ATakenToolNameSkipsThePlugin()
    {
        AddFixture();
        Policy("allow");
        var registry = new ToolRegistry([new AiDevHelpers.MCP.Core.Services.ToolDescriptor("fixture_echo", "files", DangerLevel.None, ToolMode.Allow)]);

        using var set = Add(new ServiceCollection(), registry);

        Assert.Equal(nameof(SkipReason.ToolNameTaken), Assert.Single(set.Plugins).Reason);
        Assert.Null(registry.Find("fixture_danger"));
    }

    [Fact]
    public void ADevFolderPluginLoadsAndAlwaysAsks()
    {
        AddFixture();
        Policy("allow");
        var registry = new ToolRegistry([]);
        var store = new ToolPolicyStore(PolicyFile);

        using var set = PluginHosting.Add(new ServiceCollection(), new PluginHostingOptions(
            Path.Combine(temp, "none"), Path.Combine(temp, "data"), store, new HostPluginTrust(_ => false, PluginStoreData.Empty),
            registry, NullLoggerFactory.Instance)
        {
            DevFolders = [Plugins],
        });

        Assert.True(Assert.Single(set.Plugins).DevMode);
        Assert.Equal(PolicyDecision.Ask, store.Current().Decide("fixture_echo", registry));
    }

    [Fact]
    public void AUserPluginRunsOnlyWhenTrustedAtThisHash()
    {
        AddFixture();
        Policy("allow");
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Plugins, "Fixture", "plugin.xml"))));

        foreach (var (stored, state) in new[] { (hash, "loaded"), ("00", "skipped") })
        {
            var data = new PluginStoreData(new Dictionary<string, string> { ["acme.fixture"] = stored }, []);
            using var set = PluginHosting.Add(new ServiceCollection(), new PluginHostingOptions(
                Path.Combine(temp, "none"), Path.Combine(temp, "data"), new ToolPolicyStore(PolicyFile), new HostPluginTrust(_ => true, data),
                new ToolRegistry([]), NullLoggerFactory.Instance)
            {
                UserFolder = Plugins,
            });

            Assert.Equal(state, Assert.Single(set.Plugins).State);
        }
    }

    [Fact]
    public void AnUnprotectedPolicyFileEnablesNoPlugin()
    {
        Directory.CreateDirectory(temp);
        Policy("allow");

        Assert.Null(new ToolPolicyPluginPolicy(new ToolPolicyStore(PolicyFile), () => false).ModeFor("acme.fixture"));
    }

    [Fact]
    public void TheReleasedSamplePluginLoadsFromItsPackage()
    {
        var zip = Path.Combine(AppContext.BaseDirectory, "samplefixture", "Notes-1.1.0.zip");
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, Path.Combine(Plugins, "Notes"));
        Directory.CreateDirectory(temp);
        File.WriteAllText(PolicyFile, "{\"categories\":{\"aidevhelpers.notes\":\"request\"}}");
        var registry = new ToolRegistry([]);

        using var set = Add(new ServiceCollection(), registry);

        Assert.Equal("loaded", Assert.Single(set.Plugins).State);
        Assert.Equal(DangerLevel.Low, registry.Find("notes_add")!.Level);
        Assert.Equal("aidevhelpers.notes", registry.Find("notes_list")!.Category);
    }

    [Fact]
    public void HelpAndTheApprovalRequestNameThePlugin()
    {
        AddFixture();
        Policy("request");
        var registry = ToolRegistry.Default;

        using (Add(new ServiceCollection(), registry))
        {
            Assert.Contains("\"name\":\"Fixture\",\"state\":\"loaded\"", new global::AiDevHelpers.MCP.Core.Tools.HelpTools().Help(), StringComparison.Ordinal);
            var request = ApprovalGate.CreateRequest("fixture_danger", "{}", DateTime.UtcNow);
            Assert.Equal("acme.fixture", request.Plugin);
            Assert.Equal("acme.fixture", ApprovalWire.DecodeRequest(ApprovalWire.Encode(request))!.Plugin);
            Assert.Equal("", ApprovalGate.CreateRequest("help", "{}", DateTime.UtcNow).Plugin);
        }

        Assert.DoesNotContain("Fixture", new global::AiDevHelpers.MCP.Core.Tools.HelpTools().Help(), StringComparison.Ordinal);
    }

    [Fact]
    public void SafeModeLoadsNothing()
    {
        AddFixture();
        Policy("allow");

        using var set = Add(new ServiceCollection(), new ToolRegistry([]), safeMode: true);

        Assert.Equal(nameof(SkipReason.SafeMode), Assert.Single(set.Plugins).Reason);
    }

    [Fact]
    public void ABadPolicyFileAllowsNoPlugin()
    {
        Directory.CreateDirectory(temp);
        File.WriteAllText(PolicyFile, "not json");

        Assert.Null(new ToolPolicyPluginPolicy(new ToolPolicyStore(PolicyFile)).ModeFor("acme.fixture"));
    }

    [Theory]
    [InlineData("O:BAD:(A;;FA;;;BA)(A;;FA;;;SY)(A;;0x1200a9;;;BU)", true)]
    [InlineData("O:BAD:(A;;FA;;;BA)(A;;0x1301bf;;;BU)", false)]
    [InlineData("O:BAD:(A;;FA;;;BA)(A;OICIIO;GA;;;CO)", true)]
    [InlineData("O:BUD:(A;;FA;;;BA)", false)]
    public void OnlyAdministratorsMayWriteABuiltInPlugin(string sddl, bool expected)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(sddl);

        Assert.Equal(expected, PluginFolderGuard.OnlyAdminsCanWrite(security));
    }

    [Fact]
    public void AFolderTheUserCreatedIsNotProtected()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            return; // An elevated run creates admin-owned folders.
        }

        AddFixture();

        Assert.False(PluginFolderGuard.IsProtected(Path.Combine(Plugins, "Fixture")));
    }

    [Fact]
    public async Task ThroughTheServerAPluginToolFollowsThePolicy()
    {
        AddFixture();
        Policy("allow");
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        var store = new ToolPolicyStore(PolicyFile);
        services.AddSingleton(store);
        var tray = new RefusingTray();
        services.AddSingleton<IApprovalChannel>(tray);
        using var set = Add(services, ToolRegistry.Default, store);
        var toServer = new Pipe();
        var toClient = new Pipe();
        builder.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using var provider = services.BuildServiceProvider();
        await using var server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));

        Assert.Contains(await client.ListToolsAsync(), t => t.Name == "fixture_greet");
        Assert.Equal("hello you", Text(await client.CallToolAsync("fixture_greet", new Dictionary<string, object?> { ["name"] = "you" })));

        // High: the person is asked, and a no refuses it.
        var danger = await client.CallToolAsync("fixture_danger", new Dictionary<string, object?> { ["reason"] = "test" });
        Assert.True(danger.IsError);
        Assert.NotEqual("ran", Text(danger));
        Assert.Equal(1, tray.Asked);

        Policy("deny");
        File.SetLastWriteTimeUtc(PolicyFile, DateTime.UtcNow.AddSeconds(5));
        Assert.DoesNotContain(await client.ListToolsAsync(), t => t.Name == "fixture_greet");
        Assert.True((await client.CallToolAsync("fixture_echo", new Dictionary<string, object?> { ["text"] = "x" })).IsError);

        await stop.CancelAsync();
        await Task.WhenAny(running);
    }

    // Starts a server holding the fixture with small limits, and hands the client to the test.
    private async Task WithLimitedPlugin(int maxConcurrent, Func<McpClient, Task> body)
    {
        AddFixture();
        Policy("allow");
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        var store = new ToolPolicyStore(PolicyFile);
        services.AddSingleton(store);
        using var set = PluginHosting.Add(services, new PluginHostingOptions(
            Plugins, Path.Combine(temp, "data"), store, new AlwaysTrusted(), ToolRegistry.Default,
            NullLoggerFactory.Instance)
        {
            CallTimeout = TimeSpan.FromSeconds(1),
            MaxResultCharacters = 1000,
            MaxConcurrentCalls = maxConcurrent,
        });
        var toServer = new Pipe();
        var toClient = new Pipe();
        builder.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using var provider = services.BuildServiceProvider();
        var server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));

        await body(client);

        await stop.CancelAsync();
        await Task.WhenAny(running);
    }

    private static async Task<CallToolResult> CallGreet(McpClient client, string name) =>
        await client.CallToolAsync("fixture_greet", new Dictionary<string, object?> { ["name"] = name });

    [Fact]
    public Task AHungPluginCallEndsAtTheTimeout() => WithLimitedPlugin(4, async client =>
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var result = await CallGreet(client, "hang");

        Assert.True(result.IsError);
        Assert.Contains("did not finish", Text(result), StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"took {clock.Elapsed}");
    });

    [Fact]
    public Task AnOversizedPluginResultIsRefused() => WithLimitedPlugin(4, async client =>
    {
        var result = await CallGreet(client, "huge");

        Assert.True(result.IsError);
        Assert.True(Text(result).Length < 1000);
    });

    [Fact]
    public Task AFullPluginRefusesAnotherCall() => WithLimitedPlugin(1, async client =>
    {
        var first = CallGreet(client, "hang");
        await Task.Delay(200);

        var second = await CallGreet(client, "you");

        Assert.True(second.IsError);
        Assert.Contains("busy", Text(second), StringComparison.Ordinal);
        await first;
    });

    [Fact]
    public Task APluginThatKeepsHangingIsBlocked() => WithLimitedPlugin(4, async client =>
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.True((await CallGreet(client, "hang")).IsError);
        }

        var next = await CallGreet(client, "you");

        Assert.True(next.IsError);
        Assert.Contains("blocked", Text(next), StringComparison.Ordinal);
    });

    // Loading happens once per server start, so the soak switches the policy under a loaded plugin.
    [Fact]
    public Task AThousandDenyAndAllowSwitchesLeakNoHandlesOrMemory() => WithLimitedPlugin(4, async client =>
    {
        var stamp = DateTime.UtcNow;

        async Task Switch(int round)
        {
            var allow = round % 2 == 0;
            Policy(allow ? "allow" : "deny");

            // The store reloads on a changed time stamp, which a fast loop would not otherwise move.
            File.SetLastWriteTimeUtc(PolicyFile, stamp.AddSeconds(round));
            var result = await client.CallToolAsync("fixture_echo", new Dictionary<string, object?> { ["text"] = "x" });
            Assert.Equal(!allow, result.IsError == true);
        }

        (long Memory, int Handles) Measure()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            using var process = System.Diagnostics.Process.GetCurrentProcess();
            return (GC.GetTotalMemory(forceFullCollection: true), process.HandleCount);
        }

        for (var round = 0; round < 100; round++)
        {
            await Switch(round);
        }

        var before = Measure();
        for (var round = 100; round < 1100; round++)
        {
            await Switch(round);
        }

        var after = Measure();

        Assert.True(after.Memory - before.Memory < 20_000_000, $"memory grew by {after.Memory - before.Memory} bytes");
        Assert.True(after.Handles - before.Handles < 200, $"handles grew by {after.Handles - before.Handles}");
    });

    [Fact]
    public async Task ThreeUnexpectedErrorsBlockThePluginUntilRestart()
    {
        AddFixture();
        Policy("allow");
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        var store = new ToolPolicyStore(PolicyFile);
        services.AddSingleton(store);
        using var set = Add(services, ToolRegistry.Default, store);
        var toServer = new Pipe();
        var toClient = new Pipe();
        builder.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using var provider = services.BuildServiceProvider();
        await using var server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));
        async Task<CallToolResult> Greet(string name) =>
            await client.CallToolAsync("fixture_greet", new Dictionary<string, object?> { ["name"] = name });

        // A call the client got wrong is not the plugin's fault.
        for (var i = 0; i < 3; i++)
        {
            Assert.True((await client.CallToolAsync("fixture_greet", new Dictionary<string, object?>())).IsError);
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("loaded", Assert.Single(ToolRegistry.Default.Plugins).State);
            Assert.True((await Greet("crash")).IsError);
        }

        var blocked = await client.CallToolAsync("fixture_echo", new Dictionary<string, object?> { ["text"] = "x" });
        Assert.True(blocked.IsError);
        Assert.Contains("acme.fixture", Text(blocked), StringComparison.Ordinal);
        Assert.Equal("RepeatedErrors", Assert.Single(ToolRegistry.Default.Plugins).Reason);

        await stop.CancelAsync();
        await Task.WhenAny(running);
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    private sealed class RefusingTray : IApprovalChannel
    {
        public int Asked { get; private set; }

        public Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult<ApprovalReply?>(null);
        }
    }

    private sealed class AlwaysTrusted : IPluginTrustStore
    {
        public bool IsTrusted(DiscoveredPlugin plugin) => true;
    }
}

internal sealed class BehaviorValues(string behavior) : IPluginValueSource
{
    public string? Find(string pluginId, string key, string? repository) => repository is null && key == "behavior" ? behavior : null;

    public IDisposable OnChanged(string pluginId, Action changed) => Stream.Null;
}
