using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Helpers.ModelServerHelper;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Probes the global Ollama endpoints on an interval, so their health (and any backoff) is current between calls.
/// Reads the global list each cycle, so a settings change takes effect on the next probe. A failed cycle is logged and retried.
/// </summary>
public sealed class OllamaHealthService(OllamaHealthMonitor monitor, ILogger<OllamaHealthService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var resolver = new SettingsResolver(SettingsLocations.Global(), null);
                if (Enum.TryParse<OllamaSelectStrategy>(resolver.OllamaStrategy(), ignoreCase: true, out var strategy))
                {
                    monitor.Configure(resolver.OllamaEndpoints().Select(e => new OllamaEndpoint(e.Name, e.Url, e.Primary)), strategy);
                    await monitor.ProbeOnceAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Ollama health check failed; retrying next cycle.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
