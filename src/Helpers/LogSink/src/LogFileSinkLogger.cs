using Microsoft.Extensions.Logging;

namespace AiDevHelpers.Helpers.LogSink;

/// <summary>Where the sinks write: <c>%ProgramData%\AiDevHelpers\logs</c>. The tray, the Host and the MCP server all use it.</summary>
public static class LogFolders
{
    public static string Default =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "logs");
}

/// <summary>
/// Sends ILogger entries to a <see cref="LogFileSink"/>, one line each: <c>timestamp LEVEL category: message</c>, with an exception's type
/// and message appended. Entries below <paramref name="minLevel"/> are dropped before they reach the file.
/// </summary>
public sealed class LogFileSinkLoggerProvider(LogFileSink sink, LogLevel minLevel) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new SinkLogger(sink, categoryName, minLevel);

    public void Dispose() => sink.Dispose();

    private sealed class SinkLogger(LogFileSink sink, string category, LogLevel minLevel) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= minLevel;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            if (exception is not null)
            {
                message = $"{message} {exception.GetType().Name}: {exception.Message}";
                for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
                {
                    message = $"{message} inner {inner.GetType().Name}: {inner.Message}";
                }
            }

            sink.Write($"{Code(logLevel)} {category}: {message}");
        }

        private static string Code(LogLevel level) => level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "NON",
        };
    }
}

public static class LogFileSinkLoggingExtensions
{
    /// <summary>Adds a file sink for <paramref name="channel"/> in <paramref name="directory"/> to the logging builder.</summary>
    public static ILoggingBuilder AddLogFileSink(
        this ILoggingBuilder builder,
        string directory,
        string channel,
        long maxBytes = 20_000_000,
        int retainFiles = 10,
        LogLevel minLevel = LogLevel.Information)
    {
        builder.AddProvider(new LogFileSinkLoggerProvider(new LogFileSink(directory, channel, maxBytes, retainFiles), minLevel));
        return builder;
    }
}
