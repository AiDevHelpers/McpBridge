using AiDevHelpers.Helpers.LogSink;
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

    [Fact]
    public void Tail_reads_lines_appended_after_load()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(file, "first\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        File.AppendAllText(file, "second\n");
        model.Tick();

        Assert.Equal(["first", "second"], model.Lines);
    }

    [Fact]
    public void Tail_holds_a_partial_line_until_its_newline_arrives()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(file, "first\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        File.AppendAllText(file, "half");
        model.Tick();
        Assert.Equal(["first"], model.Lines);

        File.AppendAllText(file, " done\n");
        model.Tick();
        Assert.Equal(["first", "half done"], model.Lines);
    }

    [Fact]
    public void Tail_follows_rollover_to_the_newer_file()
    {
        var first = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(first, "old\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        File.AppendAllText(first, "last of old\n");
        File.WriteAllText(Path.Combine(_dir, "tray-20261205-000002.log"), "new\n");
        model.Tick();

        Assert.Equal(["old", "last of old", "new"], model.Lines);
    }

    [Fact]
    public void Tail_restarts_a_truncated_file()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(file, "one\ntwo\nthree\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        File.WriteAllText(file, "fresh\n");
        model.Tick();

        Assert.Equal(["one", "two", "three", "fresh"], model.Lines);
    }

    [Fact]
    public void Tail_moves_on_when_the_followed_file_is_deleted()
    {
        var first = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(first, "gone soon\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        File.Delete(first);
        File.WriteAllText(Path.Combine(_dir, "tray-20261205-000002.log"), "after\n");
        model.Tick();

        Assert.Equal(["gone soon", "after"], model.Lines);
    }

    [Fact]
    public void Paused_tick_reads_nothing_until_resumed()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(file, "first\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        model.Paused = true;
        File.AppendAllText(file, "held\n");
        model.Tick();
        Assert.Equal(["first"], model.Lines);

        model.Paused = false;
        model.Tick();
        Assert.Equal(["first", "held"], model.Lines);
    }

    [Fact]
    public void Tick_for_a_channel_with_no_files_does_not_throw()
    {
        var model = new LogsViewModel(_dir) { SelectedChannel = "host" };

        model.Load();
        model.Tick();

        Assert.Empty(model.Lines);
    }

    [Fact]
    public void Malformed_lines_are_shown_and_a_time_bound_hides_them()
    {
        File.WriteAllText(Path.Combine(_dir, "tray-20261205-000001.log"),
            "not stamped at all\n\n2026-12-05T10:00:00.000 early\n2026-12-05T11:00:00.000 late\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();
        Assert.Contains("not stamped at all", model.Lines);

        model.From = new DateTime(2026, 12, 5, 10, 30, 0);

        Assert.Equal(["2026-12-05T11:00:00.000 late"], model.Lines);
    }

    [Fact]
    public void Regex_filter_matches_and_a_bad_pattern_shows_no_lines()
    {
        File.WriteAllLines(Path.Combine(_dir, "tray-20261205-000001.log"), ["two errors", "three ok"]);
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        model.UseRegex = true;
        model.SearchText = "^two";
        Assert.Equal(["two errors"], model.Lines);
        Assert.Null(model.FilterError);

        model.SearchText = "(";
        Assert.Empty(model.Lines);
        Assert.NotNull(model.FilterError);
    }

    [Fact]
    public void Regex_that_runs_too_long_is_stopped_and_reported()
    {
        File.WriteAllText(Path.Combine(_dir, "tray-20261205-000001.log"), new string('a', 40) + "!\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        model.UseRegex = true;
        model.SearchText = "(a+)+$";

        Assert.Empty(model.Lines);
        Assert.NotNull(model.FilterError);
    }

    [Fact]
    public void Export_writes_the_filtered_lines_redacted_outside_the_channel_files()
    {
        File.WriteAllText(Path.Combine(_dir, "tray-20261205-000001.log"),
            "{\"password\": \"hunter2\", \"name\": \"keep\"}\nother line\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();
        model.SearchText = "keep";

        var path = model.Export();

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("hunter2", text);
        Assert.Contains("keep", text);
        Assert.DoesNotContain("other line", text);
        Assert.Equal(["tray"], LogFiles.Channels(_dir));
    }

    [Fact]
    public void Load_of_100k_lines_takes_under_a_second()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        using (var writer = new StreamWriter(file))
        {
            for (var i = 0; i < 100_000; i++)
            {
                writer.WriteLine($"2026-12-05T10:00:00.000 line {i:D6} some message text for the page");
            }
        }

        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        model.Load();
        watch.Stop();

        Assert.Equal(2000, model.Lines.Count);
        Assert.True(watch.ElapsedMilliseconds < 1000, $"Load took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Clear_view_empties_the_lines_but_not_the_files()
    {
        var file = Path.Combine(_dir, "tray-20261205-000001.log");
        File.WriteAllText(file, "one\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "tray" };
        model.Load();

        model.ClearView();
        Assert.Empty(model.Lines);
        Assert.Equal("one\n", File.ReadAllText(file));

        File.AppendAllText(file, "two\n");
        model.Tick();
        Assert.Equal(["two"], model.Lines);
    }

    [Fact]
    public void Level_code_is_read_from_the_fixed_position_only()
    {
        Assert.Equal("WRN", LogsViewModel.LevelOf("2026-12-05T10:00:00.000 WRN probe: x"));
        Assert.Null(LogsViewModel.LevelOf("2026-12-05T10:00:00.000 NON probe: x"));
        Assert.Null(LogsViewModel.LevelOf("WRN without a timestamp"));
        Assert.Null(LogsViewModel.LevelOf("2026-12-05T10:00:00.000 WRNX probe: x"));
    }

    [Fact]
    public void Min_level_hides_lower_levels_and_keeps_the_rest()
    {
        var file = Path.Combine(_dir, "host-20261205-000001.log");
        File.WriteAllText(file,
            "2026-12-05T10:00:00.000 DBG p: debug\n" +
            "2026-12-05T10:00:01.000 INF p: info\n" +
            "2026-12-05T10:00:02.000 WRN p: warn\n" +
            "2026-12-05T10:00:03.000 ERR p: error\n");
        var model = new LogsViewModel(_dir) { SelectedChannel = "host" };
        model.Load();

        model.MinLevel = "WRN";

        Assert.Equal(2, model.Lines.Count);
        Assert.Contains("warn", model.Lines[0]);
        Assert.Contains("error", model.Lines[1]);

        model.MinLevel = null;
        Assert.Equal(4, model.Lines.Count);
    }

    [Fact]
    public void Min_level_hides_lines_without_a_level_code_and_composes_with_text()
    {
        var source = new LevelSource(
            "2026-12-05T10:00:00.000 NON AiDevHelpers: no level",
            "2026-12-05T10:00:01.000 ERR AiDevHelpers: disk full",
            "2026-12-05T10:00:02.000 ERR AiDevHelpers: timeout");
        var model = new LogsViewModel(_dir, source) { SelectedChannel = LogsViewModel.EventLogChannel };
        model.Load();

        model.MinLevel = "ERR";
        Assert.Equal(2, model.Lines.Count);

        model.SearchText = "disk";
        Assert.Equal(["2026-12-05T10:00:01.000 ERR AiDevHelpers: disk full"], model.Lines);
    }

    private sealed class LevelSource(params string[] lines) : IEventLogSource
    {
        public IReadOnlyList<string> ReadRecent(int maxLines) => lines.TakeLast(maxLines).ToList();
    }
}
