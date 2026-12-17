using System.Reflection;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>Every tool class is registered with the server, not only found by reflection: a class missing from WithTools is listed by help but never served.</summary>
public sealed class ToolRegistrationTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AiDevHelpers.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("AiDevHelpers.slnx not found above the test output folder.");
    }

    [Fact]
    public void EveryMcpToolClassIsRegisteredWithTheServer()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "MCP", "Core", "src", "McpServiceCollectionExtensions.cs"));
        var core = Assembly.Load("AiDevHelpers.MCP.Core");

        var missing = new List<string>();
        foreach (var type in core.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null))
        {
            var pattern = $@"WithTools<(?:[\w.]+\.)?{Regex.Escape(type.Name)}>";
            if (!Regex.IsMatch(registration, pattern))
            {
                missing.Add(type.Name);
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void TheRemovedFileEditConfirmToolIsNotRegistered()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "MCP", "Core", "src", "McpServiceCollectionExtensions.cs"));
        var core = Assembly.Load("AiDevHelpers.MCP.Core");

        Assert.DoesNotContain("FileEditConfirmTools", registration);
        Assert.DoesNotContain(core.GetTypes(), t => t.Name == "FileEditConfirmTools");
        Assert.DoesNotContain(core.GetTypes(), t => t.GetMethods().Any(m => m.Name == "FileEditConfirm"));
    }
}
