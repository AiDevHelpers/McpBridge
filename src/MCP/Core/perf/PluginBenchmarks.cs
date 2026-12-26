using System.IO.Compression;
using AiDevHelpers.Common;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Loader;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

BenchmarkSwitcher.FromAssembly(typeof(PluginBenchmarks).Assembly).Run(args);

/// <summary>What plugins add to the host: the policy answer for one call, and loading one plugin at startup.</summary>
[MemoryDiagnoser]
public class PluginBenchmarks
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "plugin-perf-" + Guid.NewGuid().ToString("N"));
    private ToolRegistry registry = null!;
    private ToolPolicyStore store = null!;

    [GlobalSetup]
    public void Setup()
    {
        Directory.CreateDirectory(temp);
        registry = new ToolRegistry([]);
        var modes = new List<string>();
        for (var plugin = 0; plugin < 100; plugin++)
        {
            var id = $"perf.plugin{plugin}";
            registry.Register(id, [.. Enumerable.Range(0, 20).Select(t => new AiDevHelpers.MCP.Core.Services.ToolDescriptor($"p{plugin}_tool{t}", id, DangerLevel.None, ToolMode.Allow))]);
            modes.Add($"\"{id}\":\"allow\"");
        }

        var policy = Path.Combine(temp, "policy.json");
        File.WriteAllText(policy, "{\"categories\":{" + string.Join(",", modes) + ",\"aidevhelpers.notes\":\"allow\"}}");
        store = new ToolPolicyStore(policy);
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "Notes-1.0.0.zip"), Path.Combine(temp, "Plugins", "Notes"));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        try
        {
            Directory.Delete(temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Loaded assemblies stay mapped until the process ends.
        }
    }

    [Benchmark]
    public PolicyDecision PolicyDecisionAt2000Tools() => store.Current().Decide("p99_tool19", registry);

    [Benchmark]
    public int LoadOnePlugin()
    {
        using var set = PluginHosting.Add(new ServiceCollection(), new PluginHostingOptions(
            Path.Combine(temp, "Plugins"), Path.Combine(temp, "data"), store, new Trusted(), new ToolRegistry([]),
            NullLoggerFactory.Instance, _ => new ConfigurationBuilder().Build()));
        return set.Plugins.Count;
    }

    private sealed class Trusted : IPluginTrustStore
    {
        public bool IsTrusted(DiscoveredPlugin plugin) => true;
    }
}
