using System.Windows;
using System.Windows.Threading;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.Tray;

/// <summary>
/// One approval dialog. Only an explicit Allow runs the call. Deny, closing the window, and the request's expiry all refuse it.
/// "Always allow" runs it and lets the tray allow that tool without a dialog until the person clears the choice.
/// </summary>
public partial class ApprovalWindow : Window
{
    private readonly TaskCompletionSource<ApprovalAnswer> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _expiry;

    private ApprovalWindow(ApprovalRequest request)
    {
        InitializeComponent();
        Title = Strings.Get("ApprovalTitle");
        PromptText.Text = ApprovalText.Prompt(request.Level);
        DetailText.Text = Strings.Get("ApprovalDetail");
        DenyButton.Content = Strings.Get("Deny");
        AlwaysButton.Content = Strings.Get(request.Scope.Length == 0 ? "AlwaysAllow" : "AlwaysAllowExtension");
        AllowButton.Content = Strings.Get("AllowOnce");
        ToolText.Text = request.ToolName;
        LevelText.Text = Strings.Format("ApprovalLevel", Shown(request.Level));
        ActionText.Text = Strings.Format("ApprovalAction", Shown(request.Action));
        TargetText.Text = Strings.Format("ApprovalTarget", Shown(request.Target));
        ReasonText.Text = Strings.Format("ApprovalReason", Shown(request.Reason));
        AllowButton.Click += (_, _) => Finish(ApprovalAnswer.AllowOnce);
        AlwaysButton.Click += (_, _) => Finish(ApprovalAnswer.AllowAlways);
        DenyButton.Click += (_, _) => Finish(ApprovalAnswer.Deny);
        Closed += (_, _) => _answer.TrySetResult(ApprovalAnswer.Deny);

        var remaining = request.ExpiresUtc - DateTime.UtcNow;
        _expiry = new DispatcherTimer { Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1) };
        _expiry.Tick += (_, _) => Finish(ApprovalAnswer.Deny);
    }

    /// <summary>Shows the dialog and completes with the person's answer. Call on the UI thread.</summary>
    public static Task<ApprovalAnswer> Ask(ApprovalRequest request)
    {
        var window = new ApprovalWindow(request);
        window.Show();
        window.Activate();
        window._expiry.Start();
        return window._answer.Task;
    }

    private static string Shown(string value) => string.IsNullOrWhiteSpace(value) ? Strings.Get("ApprovalNone") : value;

    private void Finish(ApprovalAnswer answer)
    {
        _expiry.Stop();
        _answer.TrySetResult(answer);
        Close();
    }
}

