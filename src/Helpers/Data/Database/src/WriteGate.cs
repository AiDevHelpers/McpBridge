namespace AiDevHelpers.Data.Database;

/// <summary>Serializes writes. A caller that cannot enter within the queue timeout gets <see cref="DataQueueTimeoutException" />.</summary>
public sealed class WriteGate(TimeSpan queueTimeout)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public TimeSpan QueueTimeout { get; } = queueTimeout;

    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        if (!await _gate.WaitAsync(QueueTimeout, ct))
        {
            throw new DataQueueTimeoutException(QueueTimeout);
        }

        return new Releaser(_gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _ = gate.Release();
            }
        }
    }
}

