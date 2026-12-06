namespace AiDevHelpers.Data.Database;

/// <summary>A write waited longer than the write gate's queue timeout. Raised before SQLite's busy timeout can fire.</summary>
public sealed class DataQueueTimeoutException(TimeSpan queueTimeout)
    : Exception($"Database write queue timed out after {queueTimeout.TotalSeconds:0.0} s.")
{
    public TimeSpan QueueTimeout { get; } = queueTimeout;
}

