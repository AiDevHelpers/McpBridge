using System.Windows;
using System.Windows.Threading;
using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.Tray;

/// <summary>
/// One secret use prompt. Deny is the default and the cancel button. Only "Allow once" allows; Deny, closing the window and the
/// expiry all deny. The text shown is already cleaned by <see cref="SecretPromptText"/>.
/// </summary>
public partial class SecretPromptWindow : Window
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _expiry;

    private SecretPromptWindow(SecretPromptDisplay display, TimeSpan wait)
    {
        InitializeComponent();
        Title = Strings.Get("SecretPromptTitle");
        IntroText.Text = Strings.Get("SecretPromptIntro");
        SecretLabel.Text = Strings.Get("SecretPromptSecret");
        CommandLabel.Text = Strings.Get("SecretPromptCommand");
        ArgumentsLabel.Text = Strings.Get("SecretPromptArguments");
        HostLabel.Text = Strings.Get("SecretPromptHost");
        DeliveryLabel.Text = Strings.Get("SecretPromptDelivery");
        NoteText.Text = Strings.Get("SecretPromptNote");
        DenyButton.Content = Strings.Get("Deny");
        AllowButton.Content = Strings.Get("AllowOnce");
        SecretText.Text = display.Secret;
        CommandText.Text = display.Executable;
        ArgumentsText.Text = display.Arguments;
        HostText.Text = display.Host;
        DeliveryText.Text = display.Delivery;
        AllowButton.Click += (_, _) => Finish(true);
        DenyButton.Click += (_, _) => Finish(false);
        Closed += (_, _) => _answer.TrySetResult(false);

        _expiry = new DispatcherTimer { Interval = wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1) };
        _expiry.Tick += (_, _) => Finish(false);
    }

    /// <summary>Shows the prompt and completes with the answer. Call on the UI thread.</summary>
    public static Task<bool> Ask(SecretPromptDisplay display, TimeSpan wait)
    {
        var window = new SecretPromptWindow(display, wait);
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
