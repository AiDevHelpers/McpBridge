using System.Collections.Concurrent;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins.Loader;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Each plugin's log level from the settings, read again after the settings file changes.</summary>
public sealed class PluginLogLevels(IPluginValueSource values) : IDisposable
{
    private readonly ConcurrentDictionary<string, LogLevel> levels = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IDisposable> watched = new(StringComparer.Ordinal);

    public LogLevel For(string pluginId)
    {
        watched.GetOrAdd(pluginId, id => values.OnChanged(id, () => levels.TryRemove(id, out _)));
        return levels.GetOrAdd(pluginId, id =>
        {
            // Names only: a number or anything else means the default.
            var stored = values.Find(id, PluginLogLevel.Key, null);
            var name = stored is not null && PluginLogLevel.Names.Contains(stored, StringComparer.Ordinal) ? stored : PluginLogLevel.Default;
            return Enum.Parse<LogLevel>(name);
        });
    }

    public void Dispose()
    {
        foreach (var watch in watched.Values)
        {
            watch.Dispose();
        }
    }
}

/// <summary>The secrets handed to plugins, so their log lines can be masked. Values that were replaced stay masked.</summary>
public sealed class SecretMask
{
    private const int Shortest = 4;
    private readonly ConcurrentDictionary<string, byte> values = new(StringComparer.Ordinal);

    public string Apply(string text) =>
        values.Keys.OrderByDescending(v => v.Length).Aggregate(text, (current, secret) => current.Replace(secret, "***", StringComparison.Ordinal));

    /// <summary>A resolver that remembers what it returns.</summary>
    public ISecretResolver Record(ISecretResolver inner) => new Recording(this, inner);

    private sealed class Recording(SecretMask mask, ISecretResolver inner) : ISecretResolver
    {
        public async ValueTask<string?> ResolveAsync(string pluginId, string key, CancellationToken cancellationToken)
        {
            var value = await inner.ResolveAsync(pluginId, key, cancellationToken).ConfigureAwait(false);
            if (value?.Length >= Shortest)
            {
                mask.values.TryAdd(value, 0);
            }

            return value;
        }
    }
}
