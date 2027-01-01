using AiDevHelpers.Common;
using System;
using System.Collections.Generic;
using AiDevHelpers.Common.Processes;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Runs tests for an IDE solution with <c>dotnet test</c> and a TRX reporter, and reads the newest run's TRX files back.
/// TRX is a documented, IDE-independent format. Visual Studio's Test Explorer results aren't exposed to extensions,
/// so IdeGetTestResults reads TRX files instead. Each run writes into its own folder under TestResults, one TRX per test project.
/// </summary>
internal static class IdeTestRunService
{
    public const string DotnetTestMode = "DotnetTest";
    public const string TestExplorerMode = "TestExplorer";
    private const string ResultsFolder = "TestResults";

    /// <summary>How long run_tests waits for a dotnet test run before it returns status "running".</summary>
    public const int DefaultWaitSeconds = 20;
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    /// <summary>Returns the configured mode. Anything other than "DotnetTest" is treated as Test Explorer.</summary>
    public static string NormalizeMode(string? mode) =>
        string.Equals(mode, DotnetTestMode, StringComparison.OrdinalIgnoreCase) ? DotnetTestMode : TestExplorerMode;

    // A .sln path gives its folder; a folder (a VS Code workspace) is used as is.
    private static string SolutionDirectory(string solutionPath)
    {
        var full = Path.GetFullPath(solutionPath);
        return Directory.Exists(full)
            ? full
            : Path.GetDirectoryName(full) ?? throw new InvalidOperationException(Strings.Get("NoSolutionDirectory"));
    }

    /// <summary>The <c>dotnet test</c> arguments that write TRX files into <paramref name="runDir"/>.</summary>
    internal static IReadOnlyList<string> TestArguments(string solutionPath, string solutionDir, string runDir, string? filter = null)
    {
        var args = UsesTestingPlatform(solutionDir)
            ? new List<string> { "test", solutionPath, "--report-xunit-trx", "--results-directory", runDir }
            : new List<string> { "test", solutionPath, "--logger", "trx", "--results-directory", runDir };
        if (!string.IsNullOrWhiteSpace(filter))
        {
            args.AddRange(["--filter", filter]);
        }

        return args;
    }

    private static readonly string[] TestingPlatformMarkers =
        ["xunit.v3", "Microsoft.Testing.Platform", "UseMicrosoftTestingPlatformRunner", "TestingPlatformDotnetTestSupport"];

    private static readonly string[] SkippedFolders = ["bin", "obj", "node_modules", ".git", "TestResults"];

    // Microsoft.Testing.Platform projects take --report-xunit-trx; VSTest projects reject it and need the trx logger.
    // A marker in any project or build props file under the solution folder counts, since props files apply to every project.
    internal static bool UsesTestingPlatform(string solutionDir)
    {
        if (!Directory.Exists(solutionDir))
        {
            return false;
        }

        return Directory.EnumerateFiles(solutionDir, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            .Where(f => !Path.GetRelativePath(solutionDir, f).Split(Path.DirectorySeparatorChar)
                .Any(part => SkippedFolders.Contains(part, StringComparer.OrdinalIgnoreCase)))
            .Any(f =>
            {
                var text = File.ReadAllText(f);
                return TestingPlatformMarkers.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));
            });
    }

    /// <summary>Runs <c>dotnet test</c> on the solution, writing one TRX per test project into a new run folder under TestResults.</summary>
    /// <summary>
    /// Starts the run and waits up to <paramref name="waitSeconds"/> for it. A run still going after that returns status "running"
    /// with its TRX folder, and keeps going in the background; get_test_results reads it once it finishes.
    /// </summary>
    public static Task<string> RunDotnetTestAsync(string solutionPath, CancellationToken ct, string? project = null, string? filter = null, int waitSeconds = DefaultWaitSeconds)
    {
        var solutionDir = SolutionDirectory(solutionPath);
        // A project file runs only that project; otherwise the whole solution runs.
        var target = project is null ? solutionPath : Path.GetFullPath(Path.Combine(solutionDir, project));
        return RunTargetAsync(target, solutionDir, ct, filter, waitSeconds);
    }

    /// <summary>
    /// Runs one project file with no solution and no IDE: the project's folder holds the TRX run. Used when no Visual Studio instance
    /// has a solution open, so run_tests still works in a worktree.
    /// </summary>
    public static Task<string> RunDotnetTestProjectAsync(string projectPath, CancellationToken ct, string? filter = null, int waitSeconds = DefaultWaitSeconds)
    {
        var full = Path.GetFullPath(projectPath);
        if (!File.Exists(full))
        {
            throw new InvalidOperationException(Strings.Format("ProjectNotFound", projectPath));
        }

        return RunTargetAsync(full, Path.GetDirectoryName(full)!, ct, filter, waitSeconds);
    }

    private static async Task<string> RunTargetAsync(string target, string solutionDir, CancellationToken ct, string? filter, int waitSeconds)
    {
        var runDir = Path.Combine(solutionDir, ResultsFolder, $"aidevhelpers-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}");

        // Not tied to the call's token: when the call returns early, the run must carry on.
        Task<CommandResult> runTask = CommandRunner.RunAsync(
            new CommandRequest
            {
                FileName = "dotnet",
                Arguments = [.. TestArguments(target, solutionDir, runDir, filter)],
                WorkingDirectory = solutionDir,
                Timeout = TimeSpan.FromMinutes(30),
                OnStarted = process => ManagedProcessRegistry.Track(process, "test run"),
            },
            CancellationToken.None);
        if (!await FinishesWithin(runTask, TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 1, 3600)), ct))
        {
            return JsonSerializer.Serialize(new
            {
                ok = true,
                status = "running",
                mode = DotnetTestMode,
                trx = runDir,
                hint = Strings.Get("DotnetTestRunningHint"),
            });
        }

        CommandResult run = await runTask;
        if (!run.Launched)
        {
            throw new InvalidOperationException(Strings.Format("DotnetTestNotStarted", run.LaunchError));
        }

        var trxFiles = TrxFilesIn(runDir);
        var summary = ReadSummary(trxFiles);
        return JsonSerializer.Serialize(new
        {
            ok = run.Success,
            exit_code = run.ExitCode,
            mode = DotnetTestMode,
            trx = runDir,
            trx_files = trxFiles.Select(f => f.FullName).ToList(),
            summary,
            projects = TrxProjects.From(trxFiles.Select(f => f.FullName)),
            timed_out = run.TimedOut,
            output_tail = Tail(run.StdOut + run.StdErr, 4000),
        });
    }

    /// <summary>True when <paramref name="work"/> completes within <paramref name="wait"/>; false when the wait ends first. Does not cancel the work.</summary>
    public static async Task<bool> FinishesWithin(Task work, TimeSpan wait, CancellationToken ct)
    {
        var finished = await Task.WhenAny(work, Task.Delay(wait, ct));
        return finished == work;
    }

    /// <summary>Reads every TRX file of the newest run folder under TestResults, summed across test projects.</summary>
    public static string GetLatestResult(string solutionPath)
    {
        var solutionDir = SolutionDirectory(solutionPath);
        var resultsDir = Path.Combine(solutionDir, ResultsFolder);
        if (!Directory.Exists(resultsDir))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Format("NoResultsFolder", ResultsFolder, solutionDir) });
        }

        // Newest run folder that holds TRX files; a TRX written directly in TestResults counts as its own run.
        var newestRun = new DirectoryInfo(resultsDir).EnumerateDirectories()
            .Where(d => TrxFilesIn(d.FullName).Count > 0)
            .OrderByDescending(d => d.LastWriteTimeUtc)
            .FirstOrDefault();
        var trxFiles = newestRun is not null
            ? TrxFilesIn(newestRun.FullName)
            : new DirectoryInfo(resultsDir).EnumerateFiles("*.trx")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(1)
                .ToList();
        if (trxFiles.Count == 0)
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Get("NoTrxResults") });
        }

        return JsonSerializer.Serialize(new
        {
            ok = true,
            trx = trxFiles.OrderByDescending(f => f.LastWriteTimeUtc).First().FullName,
            trx_files = trxFiles.Select(f => f.FullName).ToList(),
            recorded_utc = trxFiles.Max(f => f.LastWriteTimeUtc),
            summary = ReadSummary(trxFiles),
            projects = TrxProjects.From(trxFiles.Select(f => f.FullName)),
        });
    }

    private static List<FileInfo> TrxFilesIn(string directory) =>
        Directory.Exists(directory)
            ? new DirectoryInfo(directory).EnumerateFiles("*.trx", SearchOption.AllDirectories).ToList()
            : [];

    private static object ReadSummary(IReadOnlyList<FileInfo> trxFiles)
    {
        if (trxFiles.Count == 0)
        {
            return new { error = Strings.Get("TrxFileNotFound") };
        }

        int total = 0, passed = 0, failed = 0, skipped = 0;
        var failures = new List<object>();
        foreach (var file in trxFiles)
        {
            var doc = XDocument.Load(file.FullName);
            var counters = doc.Descendants(Trx + "Counters").FirstOrDefault();
            total += (int?)counters?.Attribute("total") ?? 0;
            passed += (int?)counters?.Attribute("passed") ?? 0;
            failed += (int?)counters?.Attribute("failed") ?? 0;
            skipped += (int?)counters?.Attribute("notExecuted") ?? 0;
            failures.AddRange(doc.Descendants(Trx + "UnitTestResult")
                .Where(r => string.Equals((string?)r.Attribute("outcome"), "Failed", StringComparison.OrdinalIgnoreCase))
                .Select(r => (object)new
                {
                    test_name = (string?)r.Attribute("testName"),
                    message = (string?)r.Descendants(Trx + "Message").FirstOrDefault(),
                    stack_trace = (string?)r.Descendants(Trx + "StackTrace").FirstOrDefault(),
                }));
        }

        return new { total, passed, failed, skipped, failures };
    }

    private static string Tail(string text, int maxChars) => TextLimit.Tail(text, maxChars);
}
