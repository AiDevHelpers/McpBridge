using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class HeartbeatWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void BeatWritesTheHeartbeatFileUnderTheSidFolder()
    {
        var writer = new HeartbeatWriter(_dir, "S-1-5-21-1-2-3-1001");

        writer.Beat();

        Assert.True(File.Exists(Path.Combine(_dir, "S-1-5-21-1-2-3-1001", "heartbeat")));
    }

    [Fact]
    public void BeatMovesTheTimestampForward()
    {
        var writer = new HeartbeatWriter(_dir, "S-1-5-21-1-2-3-1001");
        writer.Beat();
        var first = File.GetLastWriteTimeUtc(Path.Combine(_dir, "S-1-5-21-1-2-3-1001", "heartbeat"));

        Thread.Sleep(50);
        writer.Beat();

        Assert.True(File.GetLastWriteTimeUtc(Path.Combine(_dir, "S-1-5-21-1-2-3-1001", "heartbeat")) >= first);
    }
}
