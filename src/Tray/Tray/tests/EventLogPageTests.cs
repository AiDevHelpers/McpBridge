using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class EventLogPageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "eventlog-page-tests", Guid.NewGuid().ToString("N"));

    public EventLogPageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeEventLog(params string[] lines) : IEventLogSource
    {
        public int Calls { get; private set; }

        public IReadOnlyList<string> ReadRecent(int maxLines)
        {
            Calls++;
            return lines.TakeLast(maxLines).ToList();
        }
    }

    [Fact]
    public void FormatLine_writes_timestamp_code_source_and_message()
    {
        var line = ServiceEventLog.FormatLine(new DateTime(2026, 12, 5, 10, 0, 0, 123), "ERR", "AiDevHelpers", "service failed");

        Assert.Equal("2026-12-05T10:00:00.123 ERR AiDevHelpers: service failed", line);
    }

    [Fact]
    public void FormatLine_escapes_newlines_and_caps_long_messages()
    {
        var line = ServiceEventLog.FormatLine(new DateTime(2026, 12, 5), "WRN", "AiDevHelpers", "first\r\nsecond" + new string('x', 5000));

        Assert.Contains("first\\r\\nsecond", line);
        Assert.EndsWith("[truncated]", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void FormatLine_masks_secret_values()
    {
        var line = ServiceEventLog.FormatLine(new DateTime(2026, 12, 5), "INF", "AiDevHelpers", "{\"password\": \"hunter2\", \"name\": \"demo\"}");

        Assert.DoesNotContain("hunter2", line);
        Assert.Contains("demo", line);
    }

    [Theory]
    [InlineData((byte)1, "CRT")]
    [InlineData((byte)2, "ERR")]
    [InlineData((byte)3, "WRN")]
    [InlineData((byte)4, "INF")]
    [InlineData((byte)5, "DBG")]
    [InlineData((byte)0, "NON")]
    [InlineData(null, "NON")]
    public void Code_maps_event_levels(byte? level, string expected) => Assert.Equal(expected, ServiceEventLog.Code(level));

    [Fact]
    public void Event_log_channel_is_listed_and_loads_the_source_lines()
    {
        var source = new FakeEventLog(
            "2026-12-05T10:00:00.000 WRN AiDevHelpers: first",
            "2026-12-05T10:01:00.000 ERR AiDevHelpers: second");
        var model = new LogsViewModel(_dir, source);

        Assert.Contains(LogsViewModel.EventLogChannel, model.Channels);

        model.SelectedChannel = LogsViewModel.EventLogChannel;
        model.Load(maxLines: 10);

        Assert.Equal(1, source.Calls);
        Assert.Equal(2, model.Lines.Count);
        Assert.Contains("ERR AiDevHelpers: second", model.Lines[1]);
    }

    [Fact]
    public void Event_log_channel_is_not_listed_without_a_source()
    {
        var model = new LogsViewModel(_dir);

        Assert.DoesNotContain(LogsViewModel.EventLogChannel, model.Channels);
    }

    [Fact]
    public void Tick_does_not_reread_the_event_log()
    {
        var source = new FakeEventLog("2026-12-05T10:00:00.000 WRN AiDevHelpers: only");
        var model = new LogsViewModel(_dir, source) { SelectedChannel = LogsViewModel.EventLogChannel };
        model.Load(maxLines: 10);

        model.Tick();

        Assert.Equal(1, source.Calls);
        Assert.Single(model.Lines);
    }

    [Fact]
    public void Event_log_lines_are_filtered_by_text_and_time_like_file_lines()
    {
        var source = new FakeEventLog(
            "2026-12-05T10:00:00.000 WRN AiDevHelpers: early warning",
            "2026-12-05T11:00:00.000 ERR AiDevHelpers: late error");
        var model = new LogsViewModel(_dir, source) { SelectedChannel = LogsViewModel.EventLogChannel };
        model.Load(maxLines: 10);

        model.SearchText = "error";
        Assert.Equal(["2026-12-05T11:00:00.000 ERR AiDevHelpers: late error"], model.Lines);

        model.SearchText = string.Empty;
        model.From = new DateTime(2026, 12, 5, 10, 30, 0);
        Assert.Equal(["2026-12-05T11:00:00.000 ERR AiDevHelpers: late error"], model.Lines);
    }
}
