using AiDevHelpers.Common;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ApprovalAuditTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "approval-audit-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    public ApprovalAuditTests()
    {
        Directory.CreateDirectory(_folder);
        ApprovalAuditLog.LogPath = Path.Combine(_folder, "approvals.log");
    }

    public void Dispose()
    {
        ApprovalAuditLog.LogPath = ApprovalAuditLog.DefaultLogPath;
        Directory.Delete(_folder, recursive: true);
    }

    private string Lines() => File.Exists(ApprovalAuditLog.LogPath) ? File.ReadAllText(ApprovalAuditLog.LogPath) : string.Empty;

    private sealed class Channel(ApprovalReply? reply) : IApprovalChannel
    {
        public Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct) =>
            Task.FromResult(reply is null ? null : reply with { Nonce = request.Nonce, ArgumentsHash = request.ArgumentsHash });
    }

    [Fact(Timeout = 60000)]
    public async Task AnApprovedCallIsRecordedWithItsToolLevelAndReason()
    {
        await ApprovalGate.ApproveAsync(new Channel(new ApprovalReply("", "", Approved: true)), "terminal_session",
            "{\"action\":\"open\",\"reason\":\"open the terminal\"}", () => Now, CancellationToken.None);

        var line = Assert.Single(Lines().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("outcome=approved", line);
        Assert.Contains("tool=terminal_session", line);
        Assert.Contains("reason=\"open the terminal\"", line);
    }

    [Fact(Timeout = 60000)]
    public async Task ADeniedCallIsRecorded()
    {
        await ApprovalGate.ApproveAsync(new Channel(new ApprovalReply("", "", Approved: false)), "script_run",
            "{\"reason\":\"run it\"}", () => Now, CancellationToken.None);

        Assert.Contains("outcome=denied", Lines());
    }

    [Fact(Timeout = 60000)]
    public async Task ACallWithoutAReasonIsRecordedAsRefused()
    {
        await ApprovalGate.ApproveAsync(new Channel(new ApprovalReply("", "", Approved: true)), "script_run", "{}", () => Now, CancellationToken.None);

        Assert.Contains("outcome=refused-no-reason", Lines());
    }

    [Fact(Timeout = 60000)]
    public async Task ACallWithNoChannelIsRecordedAsRefused()
    {
        await ApprovalGate.ApproveAsync(null, "script_run", "{\"reason\":\"run it\"}", () => Now, CancellationToken.None);

        Assert.Contains("outcome=refused-no-channel", Lines());
    }

    [Fact(Timeout = 60000)]
    public async Task ArgumentsAreNotWritten()
    {
        await ApprovalGate.ApproveAsync(new Channel(new ApprovalReply("", "", Approved: true)), "script_run",
            "{\"secret\":\"hunter2\",\"reason\":\"run it\"}", () => Now, CancellationToken.None);

        Assert.DoesNotContain("hunter2", Lines());
    }
}
