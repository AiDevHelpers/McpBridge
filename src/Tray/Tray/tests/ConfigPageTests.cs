using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using AiDevHelpers.Helpers.ConfigHelper;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ConfigPageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "config-page-tests", Guid.NewGuid().ToString("N"));

    public ConfigPageTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ConfigPathOptions Options() => new()
    {
        UserRoot = _root,
        AppDataRoot = _root,
        LocalAppDataRoot = _root,
        RemoteDebuggerSearchRoots = [],
    };

    [Fact]
    public void Build_masks_secrets_and_marks_missing_files()
    {
        var present = Path.Combine(_root, "config.json");
        File.WriteAllText(present, "{\"apiKey\": \"abc123\", \"name\": \"demo\"}");
        var missing = Path.Combine(_root, "absent.json");

        var snapshot = ConfigSnapshotBuilder.Build(
            [new ConfigTarget("Present", present), new ConfigTarget("Missing", missing)],
            [_root],
            DateTime.UtcNow);

        var found = snapshot.Files.Single(file => file.Label == "Present");
        Assert.True(found.Readable);
        Assert.Contains("\"name\": \"demo\"", found.Content);
        Assert.DoesNotContain("abc123", found.Content);

        var gone = snapshot.Files.Single(file => file.Label == "Missing");
        Assert.False(gone.Readable);
        Assert.Null(gone.Content);
        Assert.NotNull(gone.Error);
    }

    [Fact]
    public void Build_refuses_a_file_outside_the_allowed_roots()
    {
        var outside = Path.Combine(_root, "outside", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "{}");
        var allowed = Path.Combine(_root, "allowed");
        Directory.CreateDirectory(allowed);

        var snapshot = ConfigSnapshotBuilder.Build([new ConfigTarget("Outside", outside)], [allowed], DateTime.UtcNow);

        var entry = Assert.Single(snapshot.Files);
        Assert.False(entry.Readable);
        Assert.Null(entry.Content);
        Assert.NotNull(entry.Error);
    }

    [Fact]
    public void Plan_lists_each_solution_once_with_its_repo_file()
    {
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(repo);
        var sln = Path.Combine(repo, "app.sln");
        File.WriteAllText(sln, string.Empty);

        var plan = ConfigTargets.Plan([sln, sln], Path.Combine(_root, "global", "config.json"), Options());

        var repoFile = SettingsLocations.Repo(repo);
        Assert.Single(plan.Targets, target => target.Path == repoFile);
        Assert.Contains(repo, plan.Roots);
    }

    [Fact]
    public void Plan_includes_vsconfig_only_when_it_exists()
    {
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(repo);
        var sln = Path.Combine(repo, "app.sln");
        File.WriteAllText(sln, string.Empty);
        var globalPath = Path.Combine(_root, "global", "config.json");

        var without = ConfigTargets.Plan([sln], globalPath, Options());
        Assert.DoesNotContain(without.Targets, target => target.Path.EndsWith(".vsconfig", StringComparison.Ordinal));

        File.WriteAllText(Path.Combine(repo, ".vsconfig"), "{}");
        var with = ConfigTargets.Plan([sln], globalPath, Options());
        Assert.Contains(with.Targets, target => target.Path == Path.Combine(repo, ".vsconfig"));
    }

    [Fact]
    public async Task Watch_emits_again_when_a_watched_file_changes()
    {
        var file = Path.Combine(_root, "config.json");
        File.WriteAllText(file, "{\"name\": \"first\"}");
        var plan = new ConfigPlan([new ConfigTarget("Repo", file)], [_root]);
        var seen = new ConcurrentQueue<string>();
        var changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var subscription = ConfigFeed.Watch(() => plan, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(30), TaskPoolScheduler.Default)
            .Subscribe(snapshot =>
            {
                var content = snapshot.Files.Single().Content ?? string.Empty;
                seen.Enqueue(content);
                if (content.Contains("second", StringComparison.Ordinal))
                {
                    changed.TrySetResult(true);
                }
            });

        await Task.Delay(300);
        File.WriteAllText(file, "{\"name\": \"second\"}");

        var finished = await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(changed.Task, finished);
        Assert.Contains(seen, content => content.Contains("first", StringComparison.Ordinal));
    }

    [Fact]
    public void Rows_follow_the_latest_snapshot()
    {
        var subject = new Subject<ConfigSnapshot>();
        using var model = new ConfigViewModel(subject, Scheduler.Immediate);

        subject.OnNext(new ConfigSnapshot(DateTime.UtcNow, [new ConfigFileEntry("User settings", "C:\\u\\settings.json", true, "{\"token\": \"***\"}", null)]));

        var row = Assert.Single(model.Rows);
        Assert.Equal("User settings", row.Label);
        Assert.True(row.Readable);
        Assert.False(model.IsEmpty);

        subject.OnNext(new ConfigSnapshot(DateTime.UtcNow, []));
        Assert.Empty(model.Rows);
        Assert.True(model.IsEmpty);
    }

    [Fact]
    public void Selected_row_shows_its_masked_content()
    {
        var subject = new Subject<ConfigSnapshot>();
        using var model = new ConfigViewModel(subject, Scheduler.Immediate);
        subject.OnNext(new ConfigSnapshot(DateTime.UtcNow,
        [
            new ConfigFileEntry("Global", "g.json", true, "{\"a\": 1}", null),
            new ConfigFileEntry("Repo", "r.json", true, "{\"token\": \"***\"}", null),
        ]));

        Assert.Equal(string.Empty, model.SelectedContent);
        model.Selected = model.Rows[1];
        Assert.Equal("{\"token\": \"***\"}", model.SelectedContent);
        model.Selected = null;
        Assert.Equal(string.Empty, model.SelectedContent);
    }
}
