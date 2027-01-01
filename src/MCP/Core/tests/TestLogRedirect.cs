using System.Runtime.CompilerServices;
using AiDevHelpers.Common;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>
/// Sends every diagnostic and audit log the tests write to a scratch folder, so test runs never add lines to the real logs under ProgramData.
/// </summary>
internal static class TestLogRedirect
{
    [ModuleInitializer]
    internal static void Redirect()
    {
        var folder = Path.Combine(Path.GetTempPath(), "aidev-test-logs-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        ApprovalAuditLog.LogPath = Path.Combine(folder, "approvals.log");
        IdeDiagnosticLog.LogPath = Path.Combine(folder, "ide-diagnostics.log");
        CallTimingLog.LogPath = Path.Combine(folder, "call-timing.log");
    }
}
