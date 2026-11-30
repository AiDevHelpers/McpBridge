using AiDevHelpers.MCP.Core.Services;
using Xunit;
public sealed class ProgressEventNamesTests
{
    [Fact]
    public void Null_or_empty_names_mean_the_defaults()
    {
        Assert.Null(AiDevHelpers.MCP.Core.ProgressReporter.ValidateEvents(null));
        Assert.Null(AiDevHelpers.MCP.Core.ProgressReporter.ValidateEvents(Array.Empty<string>()));
    }

    [Fact]
    public void Project_event_names_are_accepted()
    {
        Assert.Null(AiDevHelpers.MCP.Core.ProgressReporter.ValidateEvents(new[] { "projectBuildDone" }));
    }

    [Fact]
    public void Other_names_are_refused()
    {
        Assert.NotNull(AiDevHelpers.MCP.Core.ProgressReporter.ValidateEvents(new[] { "documentSaved" }));
    }
}

public sealed class ProgressLogTests
{
    [Fact]
    public void Entries_get_their_own_sequence_per_instance()
    {
        const int pid = 90001;
        var first = ProgressLog.Add(pid, "heartbeat", new { elapsedSeconds = 15 });
        var second = ProgressLog.Add(pid, "projectBuildDone", new { project = "A.csproj" });

        Assert.Equal(first + 1, second);
        Assert.Equal(second, ProgressLog.LastSeq(pid));
        Assert.Equal(0, ProgressLog.LastSeq(90002));
    }

    [Fact]
    public void Read_returns_only_entries_after_the_given_sequence()
    {
        const int pid = 90003;
        var first = ProgressLog.Add(pid, "heartbeat", null);
        ProgressLog.Add(pid, "projectBuildBegin", new { project = "B.csproj" });

        var after = ProgressLog.Read(pid, first);

        Assert.Single(after);
        Assert.Equal("projectBuildBegin", after[0].Name);
        Assert.Contains("B.csproj", after[0].Json);
    }

    [Fact]
    public void Log_keeps_the_newest_entries_only()
    {
        const int pid = 90004;
        for (var i = 0; i < ProgressLog.Limit + 5; i++)
        {
            ProgressLog.Add(pid, "heartbeat", new { i });
        }

        var kept = ProgressLog.Read(pid, 0);

        Assert.Equal(ProgressLog.Limit, kept.Count);
        Assert.Equal(ProgressLog.LastSeq(pid), kept[^1].Seq);
    }
}


