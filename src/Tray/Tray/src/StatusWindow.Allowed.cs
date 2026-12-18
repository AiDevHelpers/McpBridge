using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace AiDevHelpers.Tray;

/// <summary>The Always allowed tab: the tools approved with "Always allow", each with a Reset approval button.</summary>
public partial class StatusWindow
{
    private AlwaysAllowViewModel? _allowed;

    private void InitializeAllowedTab(AlwaysAllowViewModel allowed)
    {
        _allowed = allowed;
        AllowedTab.Header = Strings.Get("AllowedTab");
        AllowedIntroText.Text = Strings.Get("AllowedIntro");
        AllowedToolColumn.Header = Strings.Get("AllowedColTool");
        AllowedEmptyText.Text = allowed.EmptyText;
        AllowedGrid.ItemsSource = allowed.Rows;

        void ShowEmptyState()
        {
            AllowedEmptyText.Visibility = allowed.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            AllowedGrid.Visibility = allowed.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        }

        ShowEmptyState();
        allowed.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AlwaysAllowViewModel.IsEmpty))
            {
                ShowEmptyState();
            }
        };
        AllowedMessage.SetBinding(TextBlock.TextProperty,
            new Binding(nameof(AlwaysAllowViewModel.Message)) { Source = allowed });

        // The store can change outside this window (a new "Always allow", or the tray menu's reset), so reread it when the tab opens.
        Tabs.SelectionChanged += (_, _) =>
        {
            if (Tabs.SelectedItem == AllowedTab)
            {
                allowed.Refresh();
            }
        };
    }

    private void AllowedReset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is AlwaysAllowRow row)
        {
            _allowed?.Reset(row.Name);
        }
    }
}
