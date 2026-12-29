using AiDevHelpers.Helpers.LogSink;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using AiDevHelpers.Plugins.Loader;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class PluginLogTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pluginlog-" + Guid.NewGuid().ToString("N"));
    private readonly SecretMask mask = new();
    private readonly Dictionary<string, LogLevel> levels = [];

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private PluginLogFactory Factory(TimeProvider? clock = null) =>
        new(root, id => levels.GetValueOrDefault(id, LogLevel.Information), mask.Apply, clock);

    private string Read(string id) => Directory.Exists(Path.Combine(root, id))
        ? string.Concat(Directory.GetFiles(Path.Combine(root, id)).Order().Select(File.ReadAllText))
        : string.Empty;

    [Fact]
    public void EachPluginHasItsOwnFileAndItsOwnLiveLevel()
    {
        var factory = Factory();
        var a = factory.CreateLogger("acme.a");
        levels["acme.a"] = LogLevel.Debug;

        a.LogDebug("from a");
        factory.CreateLogger("acme.b").LogDebug("from b");
        levels["acme.a"] = LogLevel.Error;
        a.LogWarning("too quiet");

        Assert.Contains("DBG acme.a: from a", Read("acme.a"));
        Assert.DoesNotContain("too quiet", Read("acme.a"));
        Assert.Equal(string.Empty, Read("acme.b"));
    }

    [Fact]
    public async Task ASecretIsMaskedInTheMessageTheExceptionAndTheScopeBeforeTheLineIsCut()
    {
        var secret = "zq7\nWk9-" + Guid.NewGuid().ToString("N");
        await mask.Record(new Secrets(secret)).ResolveAsync("acme.a", "token", CancellationToken.None);
        var logger = Factory().CreateLogger("acme.a");

        using (logger.BeginScope("scope " + secret))
        {
            logger.LogError(new InvalidOperationException("outer", new IOException("inner " + secret)), "message {Value}", secret);
        }

        logger.LogError("{Padding}{Value}", new string('x', 4080), secret);

        var text = Read("acme.a");
        Assert.DoesNotContain("zq7", text);
        Assert.Contains("***", text);
        Assert.Contains("[scope ***]", text);
    }

    [Fact]
    public void NothingAPluginLogsThrows()
    {
        var factory = Factory();
        var logger = factory.CreateLogger("acme.a");

        logger.Log<object>(LogLevel.Error, default, new object(), new Broken(), (_, _) => throw new InvalidOperationException("formatter"));
        factory.CreateLogger("..\\escape").LogError("no file for a bad id");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "acme.blocked"), "a file where the folder goes");
        factory.CreateLogger("acme.blocked").LogError("dropped");

        Assert.Contains("unreadable", Read("acme.a"));
        Assert.Single(Directory.GetDirectories(root));
    }

    [Fact]
    public void ANewDayStartsANewFileAndOldOnesArePruned()
    {
        var clock = new Clock();
        var logger = Factory(clock).CreateLogger("acme.a");
        for (var day = 0; day < 8; day++)
        {
            logger.LogError("day {Day}", day);
            clock.Now = clock.Now.AddDays(1);
        }

        Assert.Equal(5, Directory.GetFiles(Path.Combine(root, "acme.a")).Length);
        Assert.Contains("day 7", Read("acme.a"));
    }

    [Fact]
    public async Task TheToolListsAndReadsAPluginsLog()
    {
        Factory().CreateLogger("acme.a").LogError("something broke");

        var list = await PluginLogTools.ReadAsync(root, null, "summary", null, 1500, CancellationToken.None);
        var read = await PluginLogTools.ReadAsync(root, "acme.a", "summary", null, 1500, CancellationToken.None);
        var escape = await PluginLogTools.ReadAsync(root, "..\\..\\windows", "summary", null, 1500, CancellationToken.None);

        Assert.Contains("acme.a", list);
        Assert.Contains("something broke", read);
        Assert.Contains("\"ok\":false", escape);
    }

    [Fact]
    public void TheLevelComesFromTheSettingByNameOnly()
    {
        var values = new Values();
        using var levelsFrom = new PluginLogLevels(values);

        values.Stored = "99";
        Assert.Equal(LogLevel.Information, levelsFrom.For("acme.a"));
        values.Stored = "Debug";
        values.Change();
        Assert.Equal(LogLevel.Debug, levelsFrom.For("acme.a"));
    }

    private sealed class Secrets(string value) : ISecretResolver
    {
        public ValueTask<string?> ResolveAsync(string pluginId, string key, CancellationToken cancellationToken) => new(value);
    }

    private sealed class Broken : Exception
    {
        public override string Message => throw new InvalidOperationException("message");
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Values : IPluginValueSource
    {
        private Action? changed;

        public string? Stored { get; set; }

        public string? Find(string pluginId, string key, string? repository) => Stored;

        public IDisposable OnChanged(string pluginId, Action changed)
        {
            this.changed = changed;
            return new MemoryStream();
        }

        public void Change() => changed?.Invoke();
    }
}
