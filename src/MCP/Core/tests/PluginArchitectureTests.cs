using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>Which way the plugin dependencies may point, and that a plugin built earlier still fits.</summary>
public sealed class PluginArchitectureTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "plugin-arch-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static string RepoRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "AiDevHelpers.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static List<string> References(string assembly)
    {
        using var stream = File.OpenRead(assembly);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        return [.. reader.AssemblyReferences.Select(h => reader.GetString(reader.GetAssemblyReference(h).Name))];
    }

    private string FrozenPlugin()
    {
        var folder = Path.Combine(temp, "Plugins", "Notes");
        ZipFile.ExtractToDirectory(Path.Combine(RepoRoot(), "src", "MCP", "Core", "tests", "compat", "Notes-1.1.0.zip"), folder);
        return folder;
    }

    [Fact]
    public void TheHostNeverReferencesAPlugin()
    {
        var host = References(typeof(PluginHosting).Assembly.Location);

        Assert.DoesNotContain(host, name => name.StartsWith("Notes.", StringComparison.Ordinal) || name.Contains("Fixture", StringComparison.Ordinal));
    }

    [Fact]
    public void APluginReferencesOnlyTheAbstractionsAndItsOwnAssemblies()
    {
        var folder = FrozenPlugin();

        foreach (var assembly in new[] { "Notes.Common.dll", "Notes.Core.dll" })
        {
            var ours = References(Path.Combine(folder, assembly)).Where(n => n.StartsWith("AiDevHelpers.", StringComparison.Ordinal));
            Assert.All(ours, name => Assert.Equal("AiDevHelpers.Plugins.Abstractions", name));
        }
    }

    [Fact]
    public void TheAbstractionsReferenceNothingOfOurs()
    {
        var abstractions = typeof(AiDevHelpers.Plugins.Manifest.PluginManifestReader).Assembly.Location;

        Assert.DoesNotContain(References(abstractions), name => name.StartsWith("AiDevHelpers.", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyTheHttpHostLoadsInstalledPlugins()
    {
        var root = RepoRoot();
        var callers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}tests{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && !f.Contains($"{Path.DirectorySeparatorChar}external{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && File.ReadAllText(f).Contains("PluginHosting.AddInstalledPlugins(", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .ToList();

        Assert.Equal(["src/Tray/MCP.Http/src/Program.cs"], callers);
    }

    [Fact]
    public void TheHostNamesNoPlugin()
    {
        var source = Path.Combine(RepoRoot(), "src", "MCP", "Core", "src");

        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("aidevhelpers.notes", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void APluginPackagedEarlierStillLoads()
    {
        FrozenPlugin();
        var policy = Path.Combine(temp, "policy.json");
        File.WriteAllText(policy, "{\"categories\":{\"aidevhelpers.notes\":\"request\"}}");

        using var set = PluginHosting.Add(new Microsoft.Extensions.DependencyInjection.ServiceCollection(), new PluginHostingOptions(
            Path.Combine(temp, "Plugins"), Path.Combine(temp, "data"), new ToolPolicyStore(policy), new AlwaysTrustedPlugin(),
            new ToolRegistry([]), Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));

        Assert.Equal("loaded", Assert.Single(set.Plugins).State);
    }

    private sealed class AlwaysTrustedPlugin : AiDevHelpers.Plugins.Loader.IPluginTrustStore
    {
        public bool IsTrusted(AiDevHelpers.Plugins.Loader.DiscoveredPlugin plugin) => true;
    }
}
