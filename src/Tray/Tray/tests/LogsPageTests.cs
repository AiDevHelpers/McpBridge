using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class LogsPageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "logs-page-tests", Guid.NewGuid().ToString("N"));

    public LogsPageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Sink_writes_one_line_per_message_with_newlines_neutralized()
    {
        using var sink = new LogFileSink(_dir, "tray", maxBytes: 1_000_000, retainFiles: 5);

        sink.Write("first\r\nsecond");

        var lines = File.ReadAllLines(Assert.Single(LogFiles.Find(_dir, "tray")));
        var line = Assert.Single(lines);
        Assert.Contains("first\\r\\nsecond", line);
    }

    [Fact]
    public void Sink_caps_line_length()
    {
        using var sink = new LogFileSink(_dir, "tray", maxBytes: 1_000_000, retainFiles: 5, maxLineLength: 50);

        sink.Write(new string('x', 500));

        var line = Assert.Single(File.ReadAllLines(Assert.Single(LogFiles.Find(_dir, "tray"))));
        var message = line[(line.IndexOf(' ') + 1)..];
        Assert.True(message.Length <= 50 + "[truncated]".Length);
        Assert.EndsWith("[truncated]", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Sink_masks_secret_values()
    {
        using var sink = new LogFileSink(_dir, "tray", maxBytes: 1_000_000, retainFiles: 5);

        sink.Write("{\"password\": \"hunter2\", \"name\": \"demo\"}");

        var text = File.ReadAllText(Assert.Single(LogFiles.Find(_dir, "tray")));
        Assert.DoesNotContain("hunter2", text);
        Assert.Contains("demo", text);
    }

    [Fact]
    public void Sink_rolls_to_a_new_file_and_keeps_only_the_newest_files()
    {
        using var sink = new LogFileSink(_dir, "tray", maxBytes: 300, retainFiles: 2);

        for (var i = 0; i < 60; i++)
        {
            sink.Write($"message number {i:D3} with some padding text");
        }

        var files = LogFiles.Find(_dir, "tray");
        Assert.True(files.Count <= 2, $"expected at most 2 files, found {files.Count}");
        var newest = File.ReadAllText(files.Last());
        Assert.Contains("message number 059", newest);
    }

    [Fact]
    public void Channels_are_listed_from_the_file_names()
    {
        File.WriteAllText(Path.Combine(_dir, "host-20261205-000001.log"), "a\n");
        File.WriteAllText(Path.Combine(_dir, "tray-20261205-000001.log"), "b\n");
        File.WriteAllText(Path.Combine(_dir, "unrelated.txt"), "c\n");

        Assert.Equal(["host", "tray"], LogFiles.Channels(_dir));
    }

    [Fact]
    public void Page_shows_the_last_lines_of_the_selected_channel_and_filters_them()
    {
        File.WriteAllLines(Path.Combine(_dir, "tray-20261205-000001.log"),
            ["one ok", "two error", "three ok", "four error", "five ok"]);
        var model = new LogsViewModel(_dir);

        model.SelectedChannel = "tray";
        model.Load(maxLines: 3);
        Assert.Equal(["three ok", "four error", "five ok"], model.Lines);

        model.SearchText = "error";
        Assert.Equal(["four error"], model.Lines);
    }

    [Fact]
    public void Page_with_no_selected_channel_shows_no_lines()
    {
        var model = new LogsViewModel(_dir);

        model.Load(maxLines: 10);

        Assert.Empty(model.Lines);
    }
}
