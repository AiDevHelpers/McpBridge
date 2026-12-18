using System.Text.RegularExpressions;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Architecture;

/// <summary>
/// Every IDE call goes through <c>IIdeBridge</c>, so the preferred IDE applies everywhere and tests can fake the IDE.
/// Only IdeBridgeClient.cs may touch the router or the registry, and only a composition root may create the production bridge.
/// </summary>
public sealed class IdeBridgeUsageTests
{
    private static readonly Regex DirectUse = new(@"\b(IdeInstanceRouter|VsInstanceRegistry)\s*\.", RegexOptions.CultureInvariant);

    private static readonly Regex NewBridge = new(@"\bnew\s+IdeInstanceBridge\s*\(", RegexOptions.CultureInvariant);

    private static readonly Regex Comments = new(@"//[^\r\n]*|/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>Files that build the production bridge: the server's service registration and the tray's own composition root.</summary>
    private static readonly string[] CompositionRoots = ["McpServiceCollectionExtensions.cs", "TrayApp.cs"];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("AiDevHelpers.slnx not found above the test output folder.");
    }

    /// <summary>The code of a source file with its comments removed, so a cref or a remark never counts as a use.</summary>
    internal static string CodeOnly(string source) => Comments.Replace(source, string.Empty);

    internal static bool UsesRouterDirectly(string source) => DirectUse.IsMatch(CodeOnly(source));

    internal static bool CreatesBridge(string source) => NewBridge.IsMatch(CodeOnly(source));

    private static IEnumerable<string> SourceFiles()
    {
        var root = RepoRoot();
        string[] folders = [Path.Combine("src", "MCP", "Core", "src"), Path.Combine("src", "Tray", "Tray", "src"), Path.Combine("src", "Bridge", "src")];
        return folders
            .Select(f => Path.Combine(root, f))
            .Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_bridge_client_calls_the_router_or_the_registry()
    {
        var offenders = SourceFiles()
            .Where(f => !string.Equals(Path.GetFileName(f), "IdeBridgeClient.cs", StringComparison.Ordinal))
            .Where(f => UsesRouterDirectly(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoRoot(), f))
            .ToList();

        Assert.True(offenders.Count == 0, "Use IIdeBridge instead of IdeInstanceRouter or VsInstanceRegistry in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Only_a_composition_root_creates_the_production_bridge()
    {
        var offenders = SourceFiles()
            .Where(f => !CompositionRoots.Contains(Path.GetFileName(f), StringComparer.Ordinal))
            .Where(f => CreatesBridge(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoRoot(), f))
            .ToList();

        Assert.True(offenders.Count == 0, "Take IIdeBridge from the constructor instead of creating one in: " + string.Join(", ", offenders));
    }

    [Theory]
    [InlineData("var r = await IdeInstanceRouter.CallAsync(a, b, c, ct);", true)]
    [InlineData("var x = VsInstanceRegistry.ListRunning();", true)]
    [InlineData("var x = AiDevHelpers.IdeHelpers.Core.VsInstanceRegistry.ListRunning();", true)]
    [InlineData("// IdeInstanceRouter.CallAsync is only mentioned here", false)]
    [InlineData("/// <see cref=\"IdeInstanceRouter.CallAsync\" />", false)]
    [InlineData("/* VsInstanceRegistry.ListRunning() */ var x = bridge.ListRunning();", false)]
    [InlineData("var x = bridge.ListRunning();", false)]
    public void The_scan_sees_code_and_ignores_comments(string source, bool expected) =>
        Assert.Equal(expected, UsesRouterDirectly(source));

    [Theory]
    [InlineData("var b = new IdeInstanceBridge();", true)]
    [InlineData("var b = new IdeInstanceBridge(() => list);", true)]
    [InlineData("// new IdeInstanceBridge() is created in the root", false)]
    [InlineData("var b = bridge;", false)]
    public void The_scan_sees_a_created_bridge(string source, bool expected) =>
        Assert.Equal(expected, CreatesBridge(source));
}
