using AiDevHelpers.Helpers.CodeIndexHelper;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AiDevHelpers.MCP.Core;

/// <summary>Starts the background indexer for the configured roots when the host starts, and stops it with the host.</summary>
internal sealed class CodeIndexHostedService(IOptions<CodeIndexOptions> options) : IHostedService, IDisposable
{
    /// <summary>The running indexer, or null when no roots are configured.</summary>
    public IndexCoordinator? Coordinator { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.Roots.Length > 0)
        {
            Coordinator = new IndexCoordinator(settings.Roots, settings.IndexDirectory, TimeSpan.FromMilliseconds(Math.Max(0, settings.DebounceMilliseconds)), settings.UseBridgeKeys ? new VsBridgeKeySource() : null, settings.Triage());
            Coordinator.Start();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        Coordinator?.Dispose();
        Coordinator = null;
    }
}
