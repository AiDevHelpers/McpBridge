namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>
/// Writes each feed event to the status text. A failure freezes the text so Visual Studio cannot replace it; the next
/// event (or Dispose) releases the freeze first.
/// </summary>
public sealed class FeedStatusWriter : IDisposable
{
    private readonly StatusFeed _feed;
    private readonly IStatusTextSink _sink;
    private readonly Action<FeedEvent> _onChanged;
    private bool _frozen;
    private bool _disposed;

    public FeedStatusWriter(StatusFeed feed, IStatusTextSink sink)
    {
        _feed = feed ?? throw new ArgumentNullException(nameof(feed));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _onChanged = Write;
        _feed.Changed += _onChanged;
    }

    private void Write(FeedEvent evt)
    {
        if (_disposed)
        {
            return;
        }

        if (_frozen)
        {
            _sink.Release();
            _frozen = false;
        }

        _sink.SetText(evt.Text);
        if (evt.Severity == FeedSeverity.Error)
        {
            _sink.Freeze();
            _frozen = true;
        }
    }

    /// <summary>Shows the caller's chat on an idle bar. A frozen bar (a failure) keeps its text, so the caller is not shown then.</summary>
    public void ShowCaller(string text)
    {
        if (_disposed || _frozen)
        {
            return;
        }

        _sink.SetText(text);
    }

    public void Dispose()

    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _feed.Changed -= _onChanged;
        if (_frozen)
        {
            _sink.Release();
            _frozen = false;
        }
    }
}
