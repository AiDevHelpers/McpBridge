using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using AiDevHelpers.Data.Core;
using AiDevHelpers.MCP.Core.Sessions;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Named session snapshots per repo root. A long blob is condensed first, so the quick restore stays small; the full
/// blob is kept for session_restore with full set. Snapshots live in the AiDevHelpers database, not in files.
/// </summary>
[ToolCategory("token-economy")]
[McpServerToolType]
internal sealed class SessionTools(SessionStore sessions, SavingsLedger savings, ISessionDistiller distiller)
{
    private const int DistillThresholdChars = 4000;
    private const int MaxNameLength = 200;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [McpServerTool]
    [SafeTool]
    [Description("Save a session context blob under a name for this repo root. Blobs over about 4000 characters are condensed to a quick-restore summary by the model; the full blob is kept too. Saving the same name again replaces it.")]
    public async Task<string> SessionSnapshot(
        [Description("Full path of the repo root folder")] string root,
        [Description("Name for this snapshot, for example before-refactor")] string sessionId,
        [Description("The context blob to save")] string contextBlob,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > MaxNameLength)
        {
            return Json(new { ok = false, error = "root and a sessionId of 1 to 200 characters are required." });
        }

        var clock = Stopwatch.StartNew();
        string summary = contextBlob;
        if (contextBlob.Length > DistillThresholdChars)
        {
            try
            {
                summary = await distiller.SummarizeAsync(contextBlob, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Json(new { ok = false, error = "The session could not be condensed, so nothing was saved: " + ex.Message });
            }
        }

        string payload = JsonSerializer.Serialize(new { summary, full = contextBlob, savedUtc = DateTime.UtcNow.ToString("O") });
        await sessions.SaveAsync(root, sessionId, payload, ct);

        long rawTokens = TokenEstimate.Of(contextBlob);
        long storedTokens = TokenEstimate.Of(summary);
        await savings.RecordAsync(root, "session_snapshot", rawTokens, storedTokens, (int)clock.ElapsedMilliseconds, ct);

        return Json(new { ok = true, sessionId, condensed = summary != contextBlob, rawTokens, storedTokens });
    }

    [McpServerTool]
    [SafeTool]
    [Description("Restore a session snapshot by name. Returns the quick-restore summary by default; set full to get the original blob.")]
    public async Task<string> SessionRestore(
        [Description("Full path of the repo root folder")] string root,
        [Description("The snapshot name given to session_snapshot")] string sessionId,
        [Description("Return the full original blob instead of the summary")] bool full = false,
        CancellationToken ct = default)
    {
        string? payload = await sessions.RestoreAsync(root, sessionId, ct);
        if (payload is null)
        {
            return Json(new { ok = false, error = "No snapshot with that name for this root." });
        }

        using JsonDocument doc = JsonDocument.Parse(payload);
        string text = doc.RootElement.GetProperty(full ? "full" : "summary").GetString() ?? "";
        return Json(new { ok = true, sessionId, full, text });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, JsonOptions);
}
