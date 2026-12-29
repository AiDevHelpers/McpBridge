using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins.Loader;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Plugin setting values from the settings files. The global file counts only while administrators alone can write it. It is
/// polled for changes; repo values are read on each use.
/// </summary>
public sealed class StoredPluginValues(PluginSettingsStore store, Func<string, bool> globalIsProtected, TimeSpan poll) : IPluginValueSource, IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<Action> _listeners = [];
    private Timer? _timer;
    private DateTime _seen;

    public string? Find(string pluginId, string key, string? repository) =>
        repository is null && !globalIsProtected(store.GlobalPath) ? null : store.Find(pluginId, key, repository);

    /// <summary>The global values that are ignored; none while the global file is not read.</summary>
    public IReadOnlyList<PluginSettingProblem> Check(string pluginId, IReadOnlyList<SettingDescriptor> settings) =>
        globalIsProtected(store.GlobalPath) ? store.Check(pluginId, settings, null) : [];

    public IDisposable OnChanged(string pluginId, Action changed)
    {
        lock (_gate)
        {
            if (_timer is null)
            {
                _seen = Stamp();
                _timer = new Timer(_ => Poll(), null, poll, poll);
            }

            _listeners.Add(changed);
        }

        return new Listener(this, changed);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _listeners.Clear();
        }
    }

    // A missing file has a fixed time, so creating and removing it both count as a change.
    private DateTime Stamp() => File.GetLastWriteTimeUtc(store.GlobalPath);

    private void Poll()
    {
        Action[] listeners;
        lock (_gate)
        {
            var stamp = Stamp();
            if (stamp == _seen)
            {
                return;
            }

            _seen = stamp;
            listeners = [.. _listeners];
        }

        foreach (var changed in listeners)
        {
            changed();
        }
    }

    private sealed class Listener(StoredPluginValues owner, Action changed) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._listeners.Remove(changed);
            }
        }
    }
}
