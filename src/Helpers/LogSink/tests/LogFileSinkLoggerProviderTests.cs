using Microsoft.Extensions.Logging;
using Xunit;

namespace AiDevHelpers.Helpers.LogSink.Tests;

public sealed class LogFileSinkLoggerProviderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "logsink-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string ReadHost() => File.ReadAllText(Assert.Single(LogFiles.Find(_dir, "host")));

    [Fact]
    public void Each_entry_is_one_line_with_level_and_category()
    {
        using var factory = LoggerFactory.Create(builder => builder.AddLogFileSink(_dir, "host"));
        var logger = factory.CreateLogger("AiDevHelpers.Host.Probe");

        logger.LogInformation("started {Count} sessions", 3);

        Assert.Contains("INF AiDevHelpers.Host.Probe: started 3 sessions", ReadHost());
    }

    [Fact]
    public void Entries_below_the_minimum_level_are_not_written()
    {
        using var factory = LoggerFactory.Create(builder => builder.AddLogFileSink(_dir, "host", minLevel: LogLevel.Warning));
        var logger = factory.CreateLogger("probe");

        logger.LogInformation("quiet");
        logger.LogWarning("loud");

        var text = ReadHost();
        Assert.DoesNotContain("quiet", text);
        Assert.Contains("WRN probe: loud", text);
    }

    [Fact]
    public void An_exception_is_appended_and_its_newlines_are_escaped()
    {
        using var factory = LoggerFactory.Create(builder => builder.AddLogFileSink(_dir, "host"));
        var logger = factory.CreateLogger("probe");

        logger.LogError(new InvalidOperationException("boom\nsecond line"), "failed for {Id}", 7);

        var line = Assert.Single(File.ReadAllLines(Assert.Single(LogFiles.Find(_dir, "host"))));
        Assert.Contains("ERR probe: failed for 7 InvalidOperationException: boom\\nsecond line", line);
    }

    // The warnings in the host log showed only "FileNotFoundException:" with no message, because the inner exception was dropped.
    [Fact]
    public void An_inner_exception_is_appended_so_the_real_cause_is_visible()
    {
        using var factory = LoggerFactory.Create(builder => builder.AddLogFileSink(_dir, "host"));
        var logger = factory.CreateLogger("probe");
        var inner = new IOException("the pipe was broken");

        logger.LogWarning(new InvalidOperationException("outer", inner), "pipe failed");

        var line = Assert.Single(File.ReadAllLines(Assert.Single(LogFiles.Find(_dir, "host"))));
        Assert.Contains("inner IOException: the pipe was broken", line);
    }

    [Fact]
    public void Each_channel_gets_its_own_files()
    {
        using var host = LoggerFactory.Create(builder => builder.AddLogFileSink(_dir, "host"));
        using var mcp = LoggerFactory.Create(builder => builder.AddLogFileSink(_dir, "mcp"));

        host.CreateLogger("h").LogInformation("from host");
        mcp.CreateLogger("m").LogInformation("from mcp");

        Assert.Equal(["host", "mcp"], LogFiles.Channels(_dir));
        Assert.Contains("from mcp", File.ReadAllText(Assert.Single(LogFiles.Find(_dir, "mcp"))));
    }
}
