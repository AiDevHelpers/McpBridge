using System.Reflection;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ToolCategoryCoverageTests
{
    /// <summary>The category names a tool may use. Unit 2 reads the same list for the policy file.</summary>
    private static readonly string[] Known =
    [
        "ide-read", "ide-edit", "ide-debug", "code-index", "code-work", "files", "git", "build-test", "process-exec",
        "containers-wsl", "install-setup", "config", "models", "diagnostics", "localization-lint", "server-control", "other",
    ];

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
