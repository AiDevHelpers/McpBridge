using System.Windows;

namespace AiDevHelpers.Tray;

/// <summary>The Policy tab: a mode picker per tool category, Apply through the elevated script, and what the server reports.</summary>
public partial class StatusWindow
{
    private PolicyViewModel? _policy;

    private void InitializePolicyTab(PolicyViewModel policy)
    {
        _policy = policy;
        PolicyTab.Header = Strings.Get("PolicyTab");
        PolicyIntroText.Text = Strings.Get("PolicyIntro");
        PolicyCategoryColumn.Header = Strings.Get("PolicyColCategory");
        PolicyToolsColumn.Header = Strings.Get("PolicyColTools");
        PolicyModeColumn.Header = Strings.Get("PolicyColMode");
        PolicyServerColumn.Header = Strings.Get("PolicyColServer");
        PolicyApplyButton.Content = Strings.Get("PolicyApply");
        PolicyGrid.ItemsSource = policy.Rows;
        PolicyMessage.SetBinding(System.Windows.Controls.TextBlock.TextProperty,
            new System.Windows.Data.Binding(nameof(PolicyViewModel.Message)) { Source = policy });
        PolicyServerText.SetBinding(System.Windows.Controls.TextBlock.TextProperty,
            new System.Windows.Data.Binding(nameof(PolicyViewModel.ServerText)) { Source = policy });
        PolicyApplyButton.SetBinding(System.Windows.Controls.Primitives.ButtonBase.IsEnabledProperty,
            new System.Windows.Data.Binding(nameof(PolicyViewModel.Busy)) { Source = policy, Converter = new InvertBool() });
    }

    private async void PolicyApply_Click(object sender, RoutedEventArgs e)
    {
        if (_policy is not null)
        {
            await _policy.ApplyAsync(CancellationToken.None);
            PolicyApplied?.Invoke();
        }
    }

    /// <summary>Raised after an Apply finishes, so the tray reads the server's policy again.</summary>
    public event Action? PolicyApplied;

    private sealed class InvertBool : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value is bool flag && !flag;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
