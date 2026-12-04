using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Lists the helpers with their versions and reads each helper's embedded self-test markdown (Q4: full self test).</summary>
[McpServerToolType]
internal sealed class SelfTestTools
{
    /// <summary>Helper names without the AiDevHelpers.Helpers. prefix. Each has an embedded AiDevHelpers.SelfTest.md.</summary>
    public static readonly string[] HelperNames =
    [
        "BookmarkHelper", "CodeIndexHelper", "ConfigHelper", "ErrorHelper", "ExtensionsHelper", "FileEditHelper", "ContainerHelper", "WslHelper", "LintHelper", "LocalizationHelper", "LogHelper",
        "ModelServerHelper", "OutputHelper", "PackageHelper", "ProjectHelper", "GateHelper", "SourceControlHelper", "TerminalControl", "TestingHelper", "WindowsSession",
        ScriptHelperName,
    ];

    private const string ResourceName = "AiDevHelpers.SelfTest.md";

    // Script Helper is not a library of its own here: its self-test is embedded in this assembly.
    private const string ScriptHelperName = "ScriptHelper";
    private const string ScriptHelperResourceName = "AiDevHelpers.ScriptHelper.SelfTest.md";

    private static Assembly AssemblyOf(string helper) =>
        helper == ScriptHelperName ? typeof(SelfTestTools).Assembly : Assembly.Load("AiDevHelpers.Helpers." + helper);

    [McpServerTool]
    [SafeTool]
    [Description("List the helpers with their versions, the MCP server (Core) version, and whether each helper has a self-test.")]
    public static string SelfTestList()
    {
        var helpers = HelperNames.Select(name =>
        {
            var assembly = AssemblyOf(name);
            return new
            {
                name,
                version = assembly.GetName().Version?.ToString(),
                has_self_test = ReadSelfTest(name) is not null,
            };
        });

        return JsonSerializer.Serialize(new
        {
            ok = true,
            core_version = typeof(SelfTestTools).Assembly.GetName().Version?.ToString(),
            helpers,
        });
    }

    [McpServerTool]
    [SafeTool]
    [Description("Read a helper's self-test markdown, which is embedded in its library.")]
    public static string SelfTestRead(
        [Description("Helper name, e.g. LintHelper. See self_test_list.")] string helper)
    {
        if (!HelperNames.Contains(helper, StringComparer.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Format("UnknownHelper", helper, string.Join(", ", HelperNames)) });
        }

        var name = HelperNames.First(n => string.Equals(n, helper, StringComparison.OrdinalIgnoreCase));
        var markdown = ReadSelfTest(name);
        return markdown is null
            ? JsonSerializer.Serialize(new { ok = false, error = Strings.Format("HelperHasNoSelfTest", name) })
            : JsonSerializer.Serialize(new { ok = true, helper = name, markdown });
    }

    [McpServerTool]
    [DangerousTool]
    [Description("Run the full automated self-test suite with 'dotnet test' for the AiDevHelpers solution. This does not run manual IDE or live integration checks.")]
    public static Task<string> SelfTestRunAll(
        [Description("Full path to the AiDevHelpers repository root containing AiDevHelpers.slnx")] string root,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(root) || !File.Exists(Path.Combine(root, "AiDevHelpers.slnx")))
        {
            return Task.FromResult(JsonSerializer.Serialize(new { ok = false, error = Strings.Format("SelfTestSolutionMissing", root) }));
        }

        return TestingTools.RunTests(root, verbose: true, ct);
    }

    /// <summary>The embedded self-test markdown for a helper, or null when it has none.</summary>
    internal static string? ReadSelfTest(string helper)
    {
        var assembly = AssemblyOf(helper);
        using var stream = assembly.GetManifestResourceStream(helper == ScriptHelperName ? ScriptHelperResourceName : ResourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
