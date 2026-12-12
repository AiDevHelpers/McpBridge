using System.Diagnostics;
using AiDevHelpers.Helpers.LogSink;
using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class IdeLogChannelTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ide-log-tests", Guid.NewGuid().ToString("N"));
    private readonly string _dir;
    private readonly string _root;

    public IdeLogChannelTests()
    {
        _dir = Path.Combine(_base, "logs");
        _root = Path.Combine(_base, "exthost");
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    private string WriteChannel(string name, params string[] lines)
    {
        var folder = Path.Combine(_root, "output_logging_20261205T100000");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name + ".log");
        File.WriteAllLines(file, lines);
        return file;
    }

    [Fact]
    public void Files_lists_output_logs_under_the_roots()
    {
        var file = WriteChannel("1-Extension", "a");

        var files = IdeLogChannels.Files([_root]);

        Assert.Equal([file], files);
    }

    [Fact]
    public void Files_ignores_logs_outside_output_logging_folders()
    {
        Directory.CreateDirectory(Path.Combine(_root, "other"));
        File.WriteAllText(Path.Combine(_root, "other", "x.log"), "x");

        Assert.Empty(IdeLogChannels.Files([_root]));
    }

    [Fact]
    public void Files_skips_a_missing_root()
    {
        Assert.Empty(IdeLogChannels.Files([Path.Combine(_base, "nope")]));
    }

    [Fact]
    public void Model_lists_ide_channels_with_the_prefix()
    {
        var file = WriteChannel("1-Extension", "a");

        var model = new LogsViewModel(_dir, ideLogRoots: () => [_root]);

        Assert.Contains(IdeLogChannels.Prefix + file, model.Channels);
    }

    [Fact]
    public void Model_loads_the_lines_of_an_ide_channel()
    {
        var file = WriteChannel("1-Extension", "first", "second");
        var model = new LogsViewModel(_dir, ideLogRoots: () => [_root]) { SelectedChannel = IdeLogChannels.Prefix + file };

        model.Load();

        Assert.Equal(["first", "second"], model.Lines);
    }

    [Fact]
    public void Model_tails_an_ide_channel()
    {
        var file = WriteChannel("1-Extension", "first");
        var model = new LogsViewModel(_dir, ideLogRoots: () => [_root]) { SelectedChannel = IdeLogChannels.Prefix + file };
        model.Load();

        File.AppendAllText(file, "second" + Environment.NewLine);
        model.Tick();

        Assert.Equal(["first", "second"], model.Lines);
    }

    [Fact]
    public void Model_refuses_an_ide_channel_whose_root_is_no_longer_reported()
    {
        var file = WriteChannel("1-Extension", "secret");
        var roots = new List<string> { _root };
        var model = new LogsViewModel(_dir, ideLogRoots: () => roots) { SelectedChannel = IdeLogChannels.Prefix + file };
        roots.Clear();

        model.Load();

        Assert.Empty(model.Lines);
    }

    [Fact]
    public void Model_refuses_an_ide_channel_path_outside_the_roots()
    {
        var outside = Path.Combine(_base, "outside.log");
        File.WriteAllText(outside, "secret");
        var model = new LogsViewModel(_dir, ideLogRoots: () => [_root]) { SelectedChannel = IdeLogChannels.Prefix + outside };

        model.Load();

        Assert.Empty(model.Lines);
    }

    [Fact]
    public void Load_adds_channels_that_appear_later()
    {
        var model = new LogsViewModel(_dir, ideLogRoots: () => [_root]);
        var file = WriteChannel("2-Late", "x");

        model.Load();

        Assert.Contains(IdeLogChannels.Prefix + file, model.Channels);
    }

    [Fact]
    public void Loading_100k_lines_takes_under_a_second()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllLines(file, Enumerable.Range(0, 100_000).Select(i => $"2026-12-05T10:00:00.000 line {i}"));
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };

        var watch = Stopwatch.StartNew();
        model.Load(maxLines: 100_000);
        watch.Stop();

        Assert.Equal(100_000, model.Lines.Count);
        Assert.True(watch.ElapsedMilliseconds < 1000, $"took {watch.ElapsedMilliseconds} ms");
    }
}
