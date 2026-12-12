using System.Diagnostics;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>The gate-tpm script reports a pass only when the elevated test run really happened and ran tests.</summary>
public sealed class GateTpmScriptTests
{
    private static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(Path.Combine(parts));
    }

    private static string Exit(string exitCodeLiteral, string output)
    {
        var script = RepoFile("scripts", "gate-tpm.ps1");
        var info = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add($". '{script}'; Resolve-GateExit -ExitCode {exitCodeLiteral} -Output @('{output}')");
        using var process = Process.Start(info)!;
        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return text;
    }

    [Fact]
    public void A_missing_process_exit_code_is_a_failure()
    {
        Assert.Equal("1", Exit("$null", "Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6"));
    }

    [Fact]
    public void A_passing_run_with_tests_is_a_pass()
    {
        Assert.Equal("0", Exit("0", "Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6, Duration: 5 s"));
    }

    [Fact]
    public void A_zero_exit_without_a_test_summary_is_a_failure()
    {
        Assert.Equal("1", Exit("0", "nothing ran"));
    }

    [Fact]
    public void A_run_of_zero_tests_is_a_failure()
    {
        Assert.Equal("1", Exit("0", "Passed! - Failed: 0, Passed: 0, Skipped: 0, Total: 0, Duration: 1 s"));
    }

    [Fact]
    public void A_failing_exit_code_is_kept()
    {
        Assert.Equal("7", Exit("7", "Failed! - Failed: 1, Passed: 5, Skipped: 0, Total: 6"));
    }
}
