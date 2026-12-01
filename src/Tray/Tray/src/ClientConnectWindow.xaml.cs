using System.Windows;
using System.Windows.Threading;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.Tray;

/// <summary>
/// One connection dialog. Only an explicit Allow lets the client connect. Deny, closing the window and the request's expiry all refuse it.
/// Connections have no "always allow": each new authorization asks again.
/// </summary>
public partial class ClientConnectWindow : Window
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _expiry;

    private ClientConnectWindow(ClientConnectRequest request)
    {
        InitializeComponent();
        var prompt = ClientConnectPrompt.From(request);
        Title = Strings.Get("ClientConnectTitle");
        PromptText.Text = Strings.Get("ClientConnectPrompt");
        NameText.Text = prompt.ClientName;
        RedirectText.Text = Strings.Format("ClientConnectRedirect", prompt.RedirectHostPort);
        RequestedText.Text = Strings.Format("ClientConnectRequested", prompt.RequestedLocal);
        UnverifiedText.Text = Strings.Get("ClientConnectUnverified");
        DetailText.Text = Strings.Get("ClientConnectDetail");
        DenyButton.Content = Strings.Get("Deny");
        AllowButton.Content = Strings.Get("AllowOnce");
        AllowButton.Click += (_, _) => Finish(true);
        DenyButton.Click += (_, _) => Finish(false);
        Closed += (_, _) => _answer.TrySetResult(false);

        var remaining = request.ExpiresUtc - DateTime.UtcNow;
        _expiry = new DispatcherTimer { Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1) };
        _expiry.Tick += (_, _) => Finish(false);
    }

    /// <summary>Shows the dialog and completes with the person's answer. Call on the UI thread.</summary>
    public static Task<bool> Ask(ClientConnectRequest request)
    {
        var window = new ClientConnectWindow(request);
        window.Show();
        window.Activate();
        window._expiry.Start();
        return window._answer.Task;
    }

    private void Finish(bool allowed)
    {
        _expiry.Stop();
        _answer.TrySetResult(allowed);
        Close();
    }
}
