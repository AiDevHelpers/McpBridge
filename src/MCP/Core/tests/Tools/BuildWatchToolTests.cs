using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class BuildWatchToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aidev-buildwatch-" + Guid.NewGuid().ToString("N"));

    public BuildWatchToolTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Returns_whole_file_from_zero_and_last_line_count()
    {
        string log = Path.Combine(_dir, "build.log");
        File.WriteAllText(log, "one\ntwo\nthree");

        using JsonDocument doc = JsonDocument.Parse(ErrorTools.BuildWatch(log, 0));

        Assert.Equal("one\ntwo\nthree", doc.RootElement.GetProperty("new_lines").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("last_line").GetInt32());
    }

    [Fact]
    public void Returns_only_lines_after_sinceLine()
    {
        string log = Path.Combine(_dir, "build.log");
        File.WriteAllText(log, "one\ntwo\nthree");

        using JsonDocument doc = JsonDocument.Parse(ErrorTools.BuildWatch(log, 2));

        Assert.Equal("three", doc.RootElement.GetProperty("new_lines").GetString());
    }

    [Fact]
    public void Missing_file_reports_not_ok()
    {
        using JsonDocument doc = JsonDocument.Parse(ErrorTools.BuildWatch(Path.Combine(_dir, "none.log"), 0));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }
}

