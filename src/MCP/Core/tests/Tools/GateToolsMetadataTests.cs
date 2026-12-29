using System.Reflection;
using AiDevHelpers.Common;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class GateToolsMetadataTests
{
    [Fact]
    public void GateRunIsHighRisk()
    {
        var method = typeof(GateTools).GetMethod(nameof(GateTools.GateRun))!;

        Assert.Equal(DangerLevel.High, method.GetCustomAttribute<DangerousToolAttribute>()!.Level);
    }

    [Fact]
    public void TheRepoRulesFileIsNotIgnoredAndExcludesThePluginSample()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "AiDevHelpers.slnx")))
        {
            folder = folder.Parent;
        }

        var root = folder!.FullName;
        Assert.Contains("!.aidevhelpers/repo-rules.json", File.ReadAllLines(Path.Combine(root, ".gitignore")));
        var rules = File.ReadAllText(Path.Combine(root, ".aidevhelpers", "repo-rules.json"));
        Assert.Contains("external/PluginSample", rules, StringComparison.Ordinal);
    }

    [Fact]
    public void WritingOverANonObjectRulesFileIsRefused()
    {
        var root = Path.Combine(Path.GetTempPath(), "rules-write-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".aidevhelpers"));
        File.WriteAllText(RepoRulesFile.FilePath(root), "[1]");
        try
        {
            Assert.Throws<IOException>(() => RepoRulesFile.Write(root, RepoRules.Empty));
            Assert.Equal("[1]", File.ReadAllText(RepoRulesFile.FilePath(root)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
