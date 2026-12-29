using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class PluginLogChannelTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pluginchannel-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void APluginsLogIsListedReadAndExportedUnderAPlainFileName()
    {
        var folder = Path.Combine(root, "plugins", "acme.a");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin-20260101-000001.log"), "2026-01-01T00:00:00.000 ERR acme.a: broke\n");
        var model = new LogsViewModel(root) { SelectedChannel = "plugin:acme.a" };

        model.Load();

        Assert.Contains("plugin:acme.a", model.Channels);
        Assert.Contains("broke", Assert.Single(model.Lines));
        var exported = model.Export();
        Assert.StartsWith("export-plugin-acme.a-", Path.GetFileName(exported));
        Assert.True(File.Exists(exported));
    }
}
