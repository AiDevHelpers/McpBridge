using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Lists the helpers with their versions and reads each helper's embedded self-test markdown (Q4: full self test).</summary>
[ToolCategory("diagnostics")]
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

    [McpServerTool(ReadOnly = true)]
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

    [McpServerTool(ReadOnly = true)]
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

    /// <summary>Runs the suite for a root. Replaced in tests; the default is 'dotnet test' through TestingTools.</summary>
    internal static Func<string, CancellationToken, Task<string>> SuiteRunner { get; set; } =
        (root, ct) => TestingTools.RunTests(root, verbose: true, ct: ct);

    private static readonly ConcurrentDictionary<string, Task<string>> Runs = new(StringComparer.Ordinal);

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [DangerousTool(DangerLevel.Low)]
    [Description("Start the full automated self-test suite ('dotnet test' for the AiDevHelpers solution) in the background. Returns a run_id at once; " +
                 "poll self_test_status with it. This does not run manual IDE or live integration checks.")]
    public static string SelfTestRunAll(
        [Description("Full path to the AiDevHelpers repository root containing AiDevHelpers.slnx")] string root, [Description("Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "")
    {
        if (!Directory.Exists(root) || !File.Exists(Path.Combine(root, "AiDevHelpers.slnx")))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Format("SelfTestSolutionMissing", root) });
        }

        var runId = Guid.NewGuid().ToString("N");
        Runs[runId] = Task.Run(() => SuiteRunner(root, CancellationToken.None));
        return JsonSerializer.Serialize(new { ok = true, state = "running", run_id = runId });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Return the state of a self_test_run_all run: running, or done with its result. A finished run is returned once and then forgotten.")]
    public static string SelfTestStatus([Description("run_id returned by self_test_run_all")] string runId)
    {
        if (!Runs.TryGetValue(runId, out var run))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Format("UnknownSelfTestRun", runId) });
        }

        if (!run.IsCompleted)
        {
            return JsonSerializer.Serialize(new { ok = true, state = "running", run_id = runId });
        }

        Runs.TryRemove(runId, out _);
        if (!run.IsCompletedSuccessfully)
        {
            return JsonSerializer.Serialize(new { ok = false, state = "done", run_id = runId, error = Strings.Get("SelfTestRunFailed") });
        }

        return JsonSerializer.Serialize(new { ok = true, state = "done", run_id = runId, result = JsonNode.Parse(run.Result) });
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
