using System.IO;
using System.Windows;
using System.Windows.Data;
using AiDevHelpers.ScriptHelper.Core;
using Microsoft.Win32;

namespace AiDevHelpers.Tray;

/// <summary>The Secrets tab: names, approved uses and audit lines, and the changes, each behind an administrator prompt.</summary>
public partial class StatusWindow
{
    private const string ExportFilter = "*.aidevsecrets|*.aidevsecrets";

    private SecretsViewModel? _secrets;

    public void InitializeSecretsTab(SecretsViewModel secrets)
    {
        _secrets = secrets;
        SecretsTab.Header = Strings.Get("SecretsTab");
        SecretsNameLabel.Text = Strings.Get("SecretsName");
        SecretsValueLabel.Text = Strings.Get("SecretsValue");
        SecretsPassphraseLabel.Text = Strings.Get("SecretsPassphrase");
        SecretsPassphraseHint.Text = Strings.Get("SecretsPassphraseHint");
        SecretsSaveButton.Content = Strings.Get("SecretsSave");
        SecretsRemoveButton.Content = Strings.Get("SecretsRemove");
        SecretsApproveButton.Content = Strings.Get("SecretsApprove");
        SecretsRevokeButton.Content = Strings.Get("SecretsRevoke");
        SecretsExportButton.Content = Strings.Get("SecretsExport");
        SecretsRestoreButton.Content = Strings.Get("SecretsRestore");
        SecretsRefreshButton.Content = Strings.Get("SecretsRefresh");
        SecretsMigrateIdLabel.Text = Strings.Get("SecretsUserSecretsId");
        SecretsMigrateKeyLabel.Text = Strings.Get("SecretsUserSecretsKey");
        SecretsMigrateButton.Content = Strings.Get("SecretsMigrate");
        SecretsPlaintextNote.Text = Strings.Get("SecretsPlaintextWarning");
        SecretsNameColumn.Header = Strings.Get("SecretsName");
        SecretsProtectionColumn.Header = Strings.Get("SecretsProtection");
        SecretsProjectColumn.Header = Strings.Get("SecretsProject");
        SecretsUseSecretColumn.Header = Strings.Get("SecretsName");
        SecretsProgramColumn.Header = Strings.Get("SecretsProgram");
        SecretsArgumentsColumn.Header = Strings.Get("SecretsArguments");
        SecretsHostsColumn.Header = Strings.Get("SecretsHosts");
        SecretsStatusColumn.Header = Strings.Get("SecretsStatus");

        SecretsGrid.ItemsSource = secrets.Secrets;
        SecretsUsesGrid.ItemsSource = secrets.Uses;
        SecretsAuditList.ItemsSource = secrets.Audit;
        SecretsModeText.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(SecretsViewModel.ModeText)) { Source = secrets, Mode = BindingMode.OneWay });
        SecretsMessage.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(SecretsViewModel.Message)) { Source = secrets, Mode = BindingMode.OneWay });
    }

    private void SecretsGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (SecretsGrid.SelectedItem is SecretRow row)
        {
            SecretsNameBox.Text = row.Name;
        }
    }

    private async void SecretsSave_Click(object sender, RoutedEventArgs e)
    {
        if (_secrets is null)
        {
            return;
        }

        var value = SecretsValueBox.Password;
        var passphrase = SecretsPassphraseBox.Password;
        SecretsValueBox.Clear();
        SecretsPassphraseBox.Clear();
        await _secrets.PutAsync(SecretsNameBox.Text.Trim(), value, passphrase);
    }

    private void SecretsRemove_Click(object sender, RoutedEventArgs e)
    {
        if (SecretsGrid.SelectedItem is SecretRow row)
        {
            _ = _secrets?.RemoveAsync(row.Name);
        }
    }

    private void SecretsApprove_Click(object sender, RoutedEventArgs e)
    {
        if (SecretsUsesGrid.SelectedItem is not SecretUseRow use)
        {
            return;
        }

        var dialog = new OpenFileDialog { Filter = $"{use.Executable}|{use.Executable}", Title = Strings.Get("SecretsPickProgram") };
        if (dialog.ShowDialog(this) == true)
        {
            _ = _secrets?.ApproveAsync(use, dialog.FileName);
        }
    }

    private void SecretsRevoke_Click(object sender, RoutedEventArgs e)
    {
        if (SecretsUsesGrid.SelectedItem is SecretUseRow use)
        {
            _ = _secrets?.RevokeAsync(use);
        }
    }

    private async void SecretsExport_Click(object sender, RoutedEventArgs e)
    {
        var passphrase = SecretsPassphraseBox.Password;
        SecretsPassphraseBox.Clear();
        var dialog = new SaveFileDialog { Filter = ExportFilter };
        if (_secrets is not null && dialog.ShowDialog(this) == true && await _secrets.ExportAsync(passphrase) is { } blob)
        {
            await File.WriteAllBytesAsync(dialog.FileName, blob);
        }
    }

    private async void SecretsRestore_Click(object sender, RoutedEventArgs e)
    {
        var passphrase = SecretsPassphraseBox.Password;
        SecretsPassphraseBox.Clear();
        var dialog = new OpenFileDialog { Filter = ExportFilter };
        if (_secrets is not null && dialog.ShowDialog(this) == true)
        {
            await _secrets.RestoreAsync(await File.ReadAllBytesAsync(dialog.FileName), passphrase);
        }
    }

    private void SecretsRefresh_Click(object sender, RoutedEventArgs e) => _ = _secrets?.RefreshAsync();

    private void SecretsMigrate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var file = UserSecretsSource.PathFor(SecretsMigrateIdBox.Text.Trim());
            _ = _secrets?.MigrateAsync(file, SecretsMigrateKeyBox.Text.Trim(), SecretsNameBox.Text.Trim());
        }
        catch (ArgumentException)
        {
            SecretsMigrateIdBox.SelectAll();
            SecretsMigrateIdBox.Focus();
        }
    }
}
