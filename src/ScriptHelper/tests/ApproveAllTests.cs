using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>approve-all approves every allowlisted script that is not approved in one elevated step, after the person's yes in chat.</summary>
public sealed class ApproveAllTests
{
    private sealed class FakeVerify(VerifyReport report) : IVerifyCommands
    {
        public List<string> Approved { get; } = [];

        public VerifyReport Verify(string root) => report;

        public ScanReport Scan(string root) => new(true, "scanned", []);

        public IReadOnlyList<SetupResult> AddToAllowlist(string root, Func<string, bool> confirm) => [];

        public IReadOnlyList<SetupResult> ApproveUnsigned(string root, Func<string, bool> confirm)
        {
            foreach (var script in report.Scripts.Where(s => s.Status != ApprovalStatus.Approved && confirm(s.Path)))
            {
                Approved.Add(script.Path);
            }

            return Approved.Select(p => new SetupResult(true, "approved " + p)).ToList();
        }
    }

    private sealed class Never : AiDevHelpers.Common.Contracts.IConfirmer
    {
        public int Asked { get; private set; }

        public bool Confirm(string prompt)
        {
            Asked++;
            return false;
        }
    }

    private static VerifyReport Report(params (string Path, ApprovalStatus Status)[] scripts) =>
        new(true, "verified", false, scripts.Select(s => new ScriptStatus(s.Path, s.Status, s.Status.ToString())).ToList());

    private static (int Code, string Output) Run(FakeVerify verify, Never confirmer, params string[] args)
    {
        var output = new StringWriter();
        var code = SetupCli.Run(args, new SetupCliTests.RecordingSetup(), output, verify, confirmer);
        return (code, output.ToString());
    }

    [Fact]
    public void With_the_chat_flag_every_unapproved_script_is_approved_without_a_console_question()
    {
        var verify = new FakeVerify(Report(("scripts/a.ps1", ApprovalStatus.Unsigned), ("scripts/b.ps1", ApprovalStatus.Changed), ("scripts/c.ps1", ApprovalStatus.Approved)));
        var confirmer = new Never();

        var (_, output) = Run(verify, confirmer, "approve-all", @"C:\repo", "--approved-in-chat");

        Assert.Equal(["scripts/a.ps1", "scripts/b.ps1"], verify.Approved);
        Assert.Equal(0, confirmer.Asked);
        Assert.Contains("approved scripts/a.ps1", output);
    }

    [Fact]
    public void The_status_of_each_script_is_listed_so_changed_ones_show()
    {
        var verify = new FakeVerify(Report(("scripts/a.ps1", ApprovalStatus.Changed)));

        var (_, output) = Run(verify, new Never(), "approve-all", @"C:\repo", "--approved-in-chat");

        Assert.Contains("Changed", output);
        Assert.Contains("scripts/a.ps1", output);
    }

    [Fact]
    public void Without_the_chat_flag_nothing_is_approved()
    {
        var verify = new FakeVerify(Report(("scripts/a.ps1", ApprovalStatus.Unsigned)));

        var (code, output) = Run(verify, new Never(), "approve-all", @"C:\repo");

        Assert.Equal(2, code);
        Assert.Empty(verify.Approved);
        Assert.Contains("usage", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_repo_that_is_not_registered_is_reported_not_approved()
    {
        var verify = new FakeVerify(new VerifyReport(false, "project is not registered", false, []));

        var (code, output) = Run(verify, new Never(), "approve-all", @"C:\repo", "--approved-in-chat");

        Assert.Equal(1, code);
        Assert.Contains("refused: project is not registered", output);
    }
}
