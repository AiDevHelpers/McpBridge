using System.Diagnostics;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.MCP.Core.Debugger;

/// <summary>
/// Records one ToolExecution event per tool call, timed around the call, and an Exception event when the call throws
/// (the exception is rethrown). This replaces AiDevHelpers's per-HTTP-request metric, so events now mean one tool call.
/// Gated by intercepts.debuggerTelemetry.
/// </summary>
internal static class DebuggerCallTelemetry
{
    /// <summary>True when intercepts.debuggerTelemetry is on for this repo (or globally, when no repo is locked).</summary>
    public static bool Enabled(string? repoRoot) =>
        new SettingsResolver(
            SettingsLocations.Global(),
            repoRoot is null ? null : SettingsLocations.Repo(repoRoot)).IsEnabled(SettingKeys.DebuggerTelemetry);

    public static async Task<T> RunAsync<T>(
        IDebuggerEventCapture capture,
        string toolName,
        string? clientName,
        Func<Task<T>> call,
        Func<T, bool> isError)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            T result = await call().ConfigureAwait(false);
            capture.RecordToolExecution(toolName, ElapsedMs(start), clientName, isError: isError(result));
            return result;
        }
        catch (Exception ex)
        {
            capture.RecordException(ex, toolName, clientName);
            capture.RecordToolExecution(toolName, ElapsedMs(start), clientName, isError: true, errorMessage: ex.Message);
            throw;
        }
    }

    private static long ElapsedMs(long start) => (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
}
