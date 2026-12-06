using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace AiDevHelpers.Tray;

/// <summary>
/// The Config page's files as a stream. Emits at subscribe and whenever a watched folder changes (debounced), and re-reads the plan on
/// a timer so a newly opened solution or a newly created file is picked up. Emits only when the redacted content changes.
/// </summary>
public static class ConfigFeed
{
    public static IObservable<ConfigSnapshot> Watch(Func<ConfigPlan> plan, TimeSpan debounce, TimeSpan refresh, IScheduler scheduler) =>
        Observable.Create<ConfigSnapshot>(observer =>
        {
            var signals = new Subject<Unit>();
            var watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);

            void SyncWatchers(ConfigPlan current)
            {
                var folders = current.Targets
                    .Select(target => Path.GetDirectoryName(target.Path))
                    .OfType<string>()
                    .Where(Directory.Exists)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var folder in folders.Where(folder => !watchers.ContainsKey(folder)))
                {
                    var watcher = new FileSystemWatcher(folder)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        EnableRaisingEvents = true,
                    };
                    watcher.Changed += (_, _) => signals.OnNext(Unit.Default);
                    watcher.Created += (_, _) => signals.OnNext(Unit.Default);
                    watcher.Deleted += (_, _) => signals.OnNext(Unit.Default);
                    watcher.Renamed += (_, _) => signals.OnNext(Unit.Default);
                    watchers[folder] = watcher;
                }

                foreach (var gone in watchers.Keys.Where(folder => !folders.Contains(folder)).ToList())
                {
                    watchers[gone].Dispose();
                    watchers.Remove(gone);
                }
            }

            var subscription = Observable.Merge(
                    Observable.Interval(refresh, scheduler).Select(_ => Unit.Default),
                    signals.Throttle(debounce, scheduler))
                .StartWith(Unit.Default)
                .Select(_ =>
                {
                    var current = plan();
                    SyncWatchers(current);
                    return ConfigSnapshotBuilder.Build(current.Targets, current.Roots, DateTime.UtcNow);
                })
                .DistinctUntilChanged(ConfigSnapshotBuilder.Signature)
                .Subscribe(observer);

            return () =>
            {
                subscription.Dispose();
                signals.Dispose();
                foreach (var watcher in watchers.Values)
                {
                    watcher.Dispose();
                }

                watchers.Clear();
            };
        });
}
