using AiDevHelpers.Helpers.CodeIndexHelper;
using AiDevHelpers.MCP.Core.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AiDevHelpers.MCP.Core;

/// <summary>Starts the background indexer for the configured roots when the host starts, and stops it with the host.</summary>
internal sealed class CodeIndexHostedService(IOptions<CodeIndexOptions> options, IIdeBridge bridge, IActiveFolders? active = null) : IHostedService, IDisposable
{
    /// <summary>The running indexer, or null when no roots are configured.</summary>
    public IndexCoordinator? Coordinator { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.Roots.Length > 0)
        {
            Coordinator = new IndexCoordinator(settings.Roots, settings.IndexDirectory, TimeSpan.FromMilliseconds(Math.Max(0, settings.DebounceMilliseconds)), settings.UseBridgeKeys ? new VsBridgeKeySource(bridge) : null, settings.Triage(), active);
            Coordinator.Start();
        }

        // The tray's indexer page asks this process for its status. Fire-and-forget: a pipe that cannot be served leaves the tray without a page for it.
        _adminStop = new CancellationTokenSource();
        _ = new IndexerAdmin(() => Coordinator).RunAsync(IndexerAdminWire.PipeNameForThisProcess(), _adminStop.Token);
        return Task.CompletedTask;
    }

    private CancellationTokenSource? _adminStop;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _adminStop?.Cancel();
        _adminStop = null;
        Coordinator?.Dispose();
        Coordinator = null;
    }
}
