using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>One tool as the MCP SDK exposes it, plus what the policy layer says about it. The golden file records these.</summary>
public sealed record ToolSnapshotEntry(string Name, string? Category, string Level, bool StandaloneOnly, string DescriptionHash, string SchemaHash);

public static class ToolSnapshot
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static IReadOnlyList<ToolSnapshotEntry> Build()
    {
        var entries = new List<ToolSnapshotEntry>();
        var types = typeof(McpServiceCollectionExtensions).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>(false) is not null);
        foreach (var type in types)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                         .Where(m => m.GetCustomAttribute<McpServerToolAttribute>(false) is not null))
            {
                // The SDK's own name, description and schema; the target is never invoked.
                var tool = Create(method);
                var name = tool.ProtocolTool.Name;
                entries.Add(new ToolSnapshotEntry(
                    name,
                    ToolCatalog.CategoryOf(name),
                    ToolClassification.LevelOf(name).ToString(),
                    ToolsetRouting.StandaloneOnlyTools.Contains(name),
                    Hash(tool.ProtocolTool.Description ?? string.Empty),
                    Hash(tool.ProtocolTool.InputSchema.GetRawText())));
            }
        }

        return entries.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
    }

    public static McpServerTool Create(MethodInfo method) =>
        method.IsStatic ? McpServerTool.Create(method, (object?)null) : McpServerTool.Create(method, _ => null!);

    public static string Serialize(IReadOnlyList<ToolSnapshotEntry> entries) => JsonSerializer.Serialize(entries, Json).ReplaceLineEndings("\n") + "\n";

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
