using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.Helpers.LogSink;

/// <summary>
/// The loggers of plugins: one file log per plugin under <c>{root}\{plugin id}</c>, the category being the plugin id. Secrets are
/// masked before a line is escaped or cut. Nothing here throws: what a plugin logs must not be able to stop the server.
/// </summary>
public sealed class PluginLogFactory(string root, Func<string, LogLevel> level, Func<string, string> mask, TimeProvider? clock = null)
    : ILoggerFactory
{
    /// <summary>The channel name of every plugin log file.</summary>
    public const string Channel = "plugin";

    private const long MaxBytes = 5_000_000;
    private const int RetainFiles = 5;
    private static readonly Regex IdPattern = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant);

    private readonly ConcurrentDictionary<string, LogFileSink?> _sinks = new(StringComparer.Ordinal);
    private readonly AsyncLocal<Scope?> _scopes = new();

    public static bool IsPluginId(string id) => IdPattern.IsMatch(id);

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
        // Only this factory decides where plugin lines go.
    }

    public void Dispose()
    {
    }

    // One sink for each id, so two loggers of a plugin never write over each other.
    private LogFileSink? SinkFor(string id)
    {
        if (!IsPluginId(id))
        {
            return null;
        }

        lock (_sinks)
        {
            if (_sinks.TryGetValue(id, out var existing))
            {
                return existing;
            }

            try
            {
                var folder = new DirectoryInfo(Path.Combine(root, id));
                folder.Create();
                // A link planted here would send the server's writes and pruning elsewhere.
                return _sinks[id] = folder.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    ? null
                    : new LogFileSink(folder.FullName, Channel, MaxBytes, RetainFiles, clock: clock);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again at the next line.
                return null;
            }
        }
    }

    private static string Safe(Func<string?> text)
    {
        try
        {
            return text() ?? string.Empty;
        }
        catch (Exception ex)
        {
            return $"[unreadable: {ex.GetType().Name}]";
        }
    }

    private sealed class Logger(PluginLogFactory owner, string id) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
        {
            // Kept as text, so a plugin's objects are not held.
            var text = Safe(() => state is IEnumerable<KeyValuePair<string, object>> pairs
                ? string.Join(" ", pairs.Select(p => $"{p.Key}={p.Value}"))
                : state.ToString());
            var scope = new Scope(owner, text, owner._scopes.Value);
            owner._scopes.Value = scope;
            return scope;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            try
            {
                return logLevel != LogLevel.None && logLevel >= owner_level();
            }
            catch (Exception)
            {
                return false;
            }

            LogLevel owner_level() => owner.LevelOf(id);
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            try
            {
                var line = new StringBuilder(Safe(() => formatter(state, exception)));
                for (var error = exception; error is not null && line.Length < 100_000; error = error.InnerException)
                {
                    line.Append(' ').Append(error == exception ? string.Empty : "inner ").Append(error.GetType().Name).Append(": ")
                        .Append(Safe(() => error.Message));
                }

                for (var scope = owner._scopes.Value; scope is not null; scope = scope.Parent)
                {
                    line.Append(" [").Append(scope.Text).Append(']');
                }

                var masked = owner.Mask(line.ToString());
                owner.SinkFor(id)?.Write($"{Code(logLevel)} {id}: {masked}");
            }
            catch (Exception)
            {
                // A line is lost rather than a plugin's thread taking the server down.
            }
        }

        private static string Code(LogLevel level) => level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            _ => "CRT",
        };
    }

    private LogLevel LevelOf(string id) => level(id);

    private string Mask(string text) => mask(text);

    private sealed class Scope(PluginLogFactory owner, string text, Scope? parent) : IDisposable
    {
        public string Text { get; } = text;

        public Scope? Parent { get; } = parent;

        public void Dispose() => owner._scopes.Value = Parent;
    }
}
