using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AiDevHelpers.MCP.Core.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ToolSnapshotTests
{
    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "tools.snapshot.json");

    [Fact]
    public void TheGoldenSnapshotMatchesTheTools()
    {
        var actual = ToolSnapshot.Serialize(ToolSnapshot.Build());
        if (Environment.GetEnvironmentVariable("UPDATE_TOOL_SNAPSHOT") == "1")
        {
            File.WriteAllText(GoldenPath(), actual);
        }

        Assert.Equal(File.ReadAllText(GoldenPath()).ReplaceLineEndings("\n"), actual);
    }

    [Fact]
    public void EverySdkToolNameEqualsTheSnakeCaseOfItsMethod()
    {
        // Today ToolCatalog and ToolClassification derive names with a regex. They must agree with the SDK's real name.
        var mismatches = typeof(McpServiceCollectionExtensions).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes(typeof(McpServerToolTypeAttribute), false).Length > 0)
            .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
            .Where(m => m.GetCustomAttributes(typeof(McpServerToolAttribute), false).Length > 0)
            .Select(m =>
            {
                var attribute = (McpServerToolAttribute)m.GetCustomAttributes(typeof(McpServerToolAttribute), false)[0];
                var regexName = attribute.Name ?? Regex.Replace(m.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
                return (Method: m.DeclaringType!.Name + "." + m.Name, Sdk: ToolSnapshot.Create(m).ProtocolTool.Name, Regex: regexName);
            })
            .Where(x => x.Sdk != x.Regex)
            .Select(x => $"{x.Method}: sdk={x.Sdk} regex={x.Regex}")
            .ToList();

        Assert.Empty(mismatches);
    }

    [Fact]
    public void EveryToolTheLiveHostRegistersIsInTheSnapshot()
    {
        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        var live = provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!.Select(t => t.ProtocolTool.Name).ToHashSet();
        var golden = ToolSnapshot.Build().Select(e => e.Name).ToHashSet();

        Assert.NotEmpty(live);
        Assert.Empty(live.Except(golden));
    }
}
