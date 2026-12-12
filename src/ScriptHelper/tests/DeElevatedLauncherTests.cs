using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>A fact that runs only on a desktop with a shell window, the one place a de-elevated token can be taken from.</summary>
public sealed class RequiresInteractiveShellFactAttribute : FactAttribute
{
    public RequiresInteractiveShellFactAttribute()
    {
        if (!DeElevatedLauncher.HasInteractiveShell())
            Skip = "No interactive shell window (no desktop session), so there is no de-elevated token to take.";
    }
}

/// <summary>The same, and elevated: this is the case the launcher exists for. Run it from an elevated terminal.</summary>
public sealed class RequiresElevatedShellFactAttribute : FactAttribute
{
    public RequiresElevatedShellFactAttribute()
    {
        Skip = RequiresAdministratorFactAttribute.SkipReason(DeElevatedLauncher.IsElevated())
            ?? (DeElevatedLauncher.HasInteractiveShell() ? null : "No interactive shell window.");
    }
}

public sealed class DeElevatedLauncherTests
{
    private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    private static string Tool(string name) => Path.Combine(System32, name);

    private readonly DeElevatedLauncher _launcher = new();

    [RequiresInteractiveShellFact, Trait("Category", "Admin")]
    public void StdinReachesTheChildAndItsOutputComesBack()
    {
        var result = _launcher.Run(Tool("findstr.exe"), ["^"], null, "canary-line-1\r\ncanary-line-2\r\n", TimeSpan.FromSeconds(20));

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.Contains("canary-line-1", result.StdOut);
        Assert.Contains("canary-line-2", result.StdOut);
    }

    [RequiresInteractiveShellFact, Trait("Category", "Admin")]
    public void LargeOutputComesBackWhole()
    {
        // Well past one pipe buffer, so the readers must keep up with the child; the caller must not close their handles early.
        var input = string.Concat(Enumerable.Repeat("line of text for the pipe\r\n", 50_000));
        var result = _launcher.Run(Tool("findstr.exe"), ["^"], null, input, TimeSpan.FromSeconds(60));

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.Equal(input.Length, result.StdOut.Length);
    }

    [RequiresInteractiveShellFact]
    public void TheExitCodeComesBack()
    {
        var result = _launcher.Run(Tool("findstr.exe"), ["no-such-text"], null, "abc\r\n", TimeSpan.FromSeconds(20));

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.StdOut.Trim());
    }

    [RequiresInteractiveShellFact, Trait("Category", "Admin")]
    public void StandardErrorIsCapturedSeparately()
    {
        var result = _launcher.Run(Tool("findstr.exe"), ["/F:no-such-file.txt", "x"], null, null, TimeSpan.FromSeconds(20));

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("no-such-file", result.StdErr);
    }

    [Fact]
    public void DiagLauncherState()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"DIAG elevated={DeElevatedLauncher.IsElevated()} shell={DeElevatedLauncher.HasInteractiveShell()} session={System.Diagnostics.Process.GetCurrentProcess().SessionId} user={Environment.UserName} interactive={Environment.UserInteractive}");
        try
        {
            var r = _launcher.Run(Tool("PING.EXE"), ["-n", "3", "127.0.0.1"], null, null, TimeSpan.FromSeconds(10));
            sb.AppendLine($"DIAG run ok exit={r.ExitCode} timedOut={r.TimedOut}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"DIAG run threw {ex.GetType().Name}: {ex.Message}");
        }
        Assert.Fail(sb.ToString());
    }

    [Fact]
    public void DiagSlowChildAttempt()
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            var r = _launcher.Run(Tool("PING.EXE"), ["-n", "40", "127.0.0.1"], null, null, TimeSpan.FromSeconds(2));
            sb.AppendLine($"DIAG slow run ok exit={r.ExitCode} timedOut={r.TimedOut}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"DIAG slow run threw {ex.GetType().Name}: {ex.Message}");
        }
        Assert.Fail(sb.ToString());
    }

    [RequiresInteractiveShellFact]
    public void ASlowChildIsKilledAtTheTimeout()
    {
        var started = DateTime.UtcNow;

        var result = _launcher.Run(Tool("PING.EXE"), ["-n", "40", "127.0.0.1"], null, null, TimeSpan.FromSeconds(2));

        Assert.True(result.TimedOut);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
    }

    [RequiresInteractiveShellFact, Trait("Category", "Admin")]
    public void TheParentEnvironmentIsNotInherited()
    {
        Environment.SetEnvironmentVariable("AIDEV_SPIKE_CANARY", "should-not-reach-the-child");
        try
        {
            var result = _launcher.Run(Tool("cmd.exe"), ["/c", "set"], null, null, TimeSpan.FromSeconds(20));

            Assert.True(result.ExitCode == 0, $"exit {result.ExitCode} out [{result.StdOut}] err [{result.StdErr}]");
            Assert.Contains("USERNAME=", result.StdOut, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("AIDEV_SPIKE_CANARY", result.StdOut, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AIDEV_SPIKE_CANARY", null);
        }
    }

    [RequiresInteractiveShellFact]
    public void AMissingProgramIsAnErrorNotAHang()
    {
        Assert.Throws<InvalidOperationException>(() => _launcher.Run(Path.Combine(System32, "no-such-program.exe"), [], null, null, TimeSpan.FromSeconds(5)));
    }

    [RequiresInteractiveShellFact]
    public void ARelativeProgramPathIsRefused()
    {
        Assert.Throws<ArgumentException>(() => _launcher.Run("findstr.exe", [], null, null, TimeSpan.FromSeconds(5)));
    }

    [RequiresElevatedShellFact, Trait("Category", "Admin")]
    public void AnElevatedParentLaunchesAChildThatIsNotElevated()
    {
        Assert.True(DeElevatedLauncher.IsElevated());

        var result = _launcher.Run(Tool("whoami.exe"), ["/groups"], null, null, TimeSpan.FromSeconds(20));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Medium Mandatory Level", result.StdOut, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("High Mandatory Level", result.StdOut, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresElevatedShellFact]
    public void TheElevatedParentsStdinRoundTripStillWorksThroughTheToken()
    {
        var result = _launcher.Run(Tool("findstr.exe"), ["^"], null, "elevated-canary\r\n", TimeSpan.FromSeconds(20));

        Assert.Contains("elevated-canary", result.StdOut);
    }
}
