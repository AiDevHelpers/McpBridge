using System.ComponentModel;
using System.Windows;
using System.Windows.Data;

namespace AiDevHelpers.Tray;

/// <summary>The Indexer tab: state, pause and resume, one row per solution with a re-index button, and the root, folder and base ref settings.</summary>
public partial class StatusWindow
{
    private IndexerViewModel? _indexer;

    private void InitializeIndexerTab(IndexerViewModel indexer)
    {
        _indexer = indexer;
        IndexerTab.Header = Strings.Get("IndexerTab");
        IndexerPauseButton.Content = Strings.Get("IndexerPause");
        IndexerResumeButton.Content = Strings.Get("IndexerResume");
        IndexerOpenFolderButton.Content = Strings.Get("IndexerOpenFolder");
        IndexerSolutionColumn.Header = Strings.Get("IndexerColSolution");
        IndexerLayerColumn.Header = Strings.Get("IndexerColLayer");
        IndexerFilesColumn.Header = Strings.Get("IndexerColFiles");
        IndexerStateColumn.Header = Strings.Get("IndexerColState");
        IndexerRootsLabel.Text = Strings.Get("IndexerRootsLabel");
        IndexerAddRootButton.Content = Strings.Get("IndexerAddRoot");
        IndexerRemoveRootButton.Content = Strings.Get("IndexerRemoveRoot");
        IndexerIndexDirLabel.Text = Strings.Get("IndexerIndexDirLabel");
        IndexerBaseRefLabel.Text = Strings.Get("IndexerBaseRefLabel");
        IndexerSaveButton.Content = Strings.Get("IndexerSave");

        IndexerGrid.ItemsSource = indexer.Solutions;
        IndexerRootsList.ItemsSource = indexer.Roots;
        IndexerStateText.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(IndexerViewModel.StateText)) { Source = indexer, Mode = BindingMode.OneWay });
        IndexerQueueText.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(IndexerViewModel.QueueText)) { Source = indexer, Mode = BindingMode.OneWay });
        IndexerErrorText.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(IndexerViewModel.ErrorText)) { Source = indexer, Mode = BindingMode.OneWay });
        IndexerMessage.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(IndexerViewModel.Message)) { Source = indexer, Mode = BindingMode.OneWay });
        IndexerIndexDirBox.Text = indexer.IndexDirectory ?? string.Empty;
        IndexerBaseRefBox.Text = indexer.BaseRef ?? string.Empty;
        indexer.PropertyChanged += OnIndexerChanged;
        RefreshIndexerButtons();
    }

    private void OnIndexerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IndexerViewModel.CanPause) or nameof(IndexerViewModel.CanResume))
        {
            RefreshIndexerButtons();
        }
    }

    private void RefreshIndexerButtons()
    {
        IndexerPauseButton.IsEnabled = _indexer?.CanPause == true;
        IndexerResumeButton.IsEnabled = _indexer?.CanResume == true;
    }

    private void IndexerPause_Click(object sender, RoutedEventArgs e) => _ = _indexer?.PauseAsync();

    private void IndexerResume_Click(object sender, RoutedEventArgs e) => _ = _indexer?.ResumeAsync();

    private void IndexerOpenFolder_Click(object sender, RoutedEventArgs e) => _indexer?.OpenIndexFolder();

    private void IndexerReindex_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: IndexerSolutionRow row })
        {
            _ = _indexer?.ReindexAsync(row.Solution);
        }
    }

    private void IndexerAddRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_indexer?.AddRoot(IndexerRootBox.Text.Trim()) == true)
        {
            IndexerRootBox.Clear();
        }
    }

    private void IndexerRemoveRoot_Click(object sender, RoutedEventArgs e)
    {
        if (IndexerRootsList.SelectedItem is string root)
        {
            _indexer?.RemoveRoot(root);
        }
    }

    private void IndexerSave_Click(object sender, RoutedEventArgs e) => _indexer?.SaveSettings(IndexerIndexDirBox.Text, IndexerBaseRefBox.Text);
}
