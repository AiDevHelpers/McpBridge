using AiDevHelpers.MCP.Core.Services;
using System.Reflection;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ToolCategoryCoverageTests
{
    private static readonly IReadOnlyList<string> Known = ToolCatalog.Categories;

    private static IEnumerable<(Type Type, MethodInfo Method)> Tools() =>
        typeof(McpServiceCollectionExtensions).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>(false) is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .Where(m => m.GetCustomAttribute<McpServerToolAttribute>(false) is not null)
                .Select(m => (t, m)));

    private static string? CategoryOf(Type type, MethodInfo method) =>
        (method.GetCustomAttribute<ToolCategoryAttribute>(false) ?? type.GetCustomAttribute<ToolCategoryAttribute>(false))?.Name;

    [Fact]
    public void EveryToolResolvesToACategory()
    {
        var missing = Tools().Where(t => CategoryOf(t.Type, t.Method) is null).Select(t => $"{t.Type.Name}.{t.Method.Name}").ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryCategoryNameIsKnown()
    {
        var unknown = Tools()
            .Select(t => (Name: CategoryOf(t.Type, t.Method), Tool: $"{t.Type.Name}.{t.Method.Name}"))
            .Where(t => t.Name is not null && !Known.Contains(t.Name, StringComparer.Ordinal))
            .Select(t => $"{t.Tool}: {t.Name}")
            .ToList();

        Assert.Empty(unknown);
    }

    [Fact]
    public void ADangerousToolIsNeverInOther()
    {
        var offenders = Tools()
            .Where(t => CategoryOf(t.Type, t.Method) == "other" && t.Method.GetCustomAttribute<DangerousToolAttribute>(false) is not null)
            .Select(t => $"{t.Type.Name}.{t.Method.Name}")
            .ToList();

        Assert.Empty(offenders);
    }
}

public sealed class GhReadToolTests
{
    private static readonly string[] GhTools = ["GhPr", "GhIssue", "GhRun", "GhWorkflow", "GhRelease", "GhRepo", "GhLabel", "GhSearch"];

    [Fact]
    public void EveryGhReadToolIsSafeNotDangerousAndAnMcpTool()
    {
        foreach (var name in GhTools)
        {
            var method = typeof(GitHubTools).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(method);
            Assert.NotNull(method!.GetCustomAttribute<McpServerToolAttribute>(false));
            Assert.NotNull(method.GetCustomAttribute<SafeToolAttribute>(false));
            Assert.Null(method.GetCustomAttribute<DangerousToolAttribute>(false));
        }
    }

    [Fact]
    public async Task AnActionOutsideTheReadCatalogIsRefusedBeforeGhRuns()
    {
        var json = await GitHubTools.GhPr(Path.GetTempPath(), "merge", number: 7);

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("merge", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void GhPlanIsSafeAndGhConfirmIsDangerous()
    {
        var plan = typeof(GitHubTools).GetMethod("GhPlan", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var confirm = typeof(GitHubTools).GetMethod("GhConfirm", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(plan!.GetCustomAttribute<SafeToolAttribute>(false));
        Assert.Equal(DangerLevel.Low, confirm!.GetCustomAttribute<DangerousToolAttribute>(false)!.Level);
        Assert.Null(confirm!.GetCustomAttribute<SafeToolAttribute>(false));
    }

    [Fact]
    public async Task AMissingFolderIsRefusedBeforeGhRuns()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-folder-" + Guid.NewGuid().ToString("N"));

        var json = await GitHubTools.GhRepo(missing, "view");

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }
}
