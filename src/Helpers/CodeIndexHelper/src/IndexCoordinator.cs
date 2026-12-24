namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// Keeps the indexes of the configured roots current without blocking anyone. It scans each root for solutions,
/// indexes them in the background, watches the roots, and re-indexes only what a change touches after a short
/// debounce. A reconcile pass (modification time and size, then hash) recovers events the watcher missed. A git
/// <c>HEAD</c> change re-indexes the files that differ between the old and new commit.
/// Queries open their own read connection, so they are answered from whatever is indexed while work continues.
/// </summary>
public sealed class IndexCoordinator : IDisposable
{
    private const int WatcherBufferBytes = 64 * 1024;

    private readonly IReadOnlyList<string> _roots;
    private readonly string? _indexDirectory;
    private readonly TimeSpan _debounce;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _work = new(1, 1);
    private readonly Dictionary<string, CodeIndex> _writers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _projectFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _heads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _buffers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _headChanges = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _watched = new(StringComparer.OrdinalIgnoreCase);
    private Timer? _timer;
    private bool _paused;
    private bool _disposed;

    private readonly ISymbolKeySource? _keySource;
    private readonly ISecretTriage? _triage;

    /// <param name="keySource">Optional source of exact symbol keys (the Visual Studio bridge); null keeps the keys built from syntax.</param>
    /// <param name="triage">Optional second opinion for ambiguous secret candidates; null redacts every candidate.</param>
    public IndexCoordinator(IReadOnlyList<string> roots, string? indexDirectory, TimeSpan? debounce = null, ISymbolKeySource? keySource = null, ISecretTriage? triage = null, IActiveFolders? active = null)
    {
        _active = active;
        if (active is not null)
            active.Changed += OnActiveChanged;

        _keySource = keySource;
        _triage = triage;
        _roots = roots.Select(Path.GetFullPath).ToList();
        _indexDirectory = indexDirectory;
        _debounce = debounce ?? TimeSpan.FromSeconds(1);
    }

    /// <summary>Raised from a background thread as work starts and finishes.</summary>
    public event Action<IndexEvent>? Changed;

    public IReadOnlyCollection<string> Solutions
    {
        get
        {
            lock (_gate)
                return _projectFolders.Keys.ToList();
        }
    }

    public bool IsPaused => _paused;

    /// <summary>Starts the watchers and a background reconcile; returns at once.</summary>
    public void Start()
    {
        foreach (var root in _roots.Where(Directory.Exists))
            Watch(root);

        _ = Task.Run(() => ReconcileAllAsync());
    }

    private void Watch(string folder)
    {
        lock (_gate)
        {
            if (_disposed || !_watched.Add(folder))
                return;
        }

        var watcher = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = WatcherBufferBytes,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Created += (_, e) => NotifyChanged(e.FullPath);
        watcher.Changed += (_, e) => NotifyChanged(e.FullPath);
        watcher.Deleted += (_, e) => NotifyChanged(e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            NotifyChanged(e.OldFullPath);
            NotifyChanged(e.FullPath);
        };
        watcher.Error += (_, _) => _ = Task.Run(() => ReconcileAllAsync()); // events were dropped: reconcile everything
        watcher.EnableRaisingEvents = true;
        lock (_gate)
            _watchers.Add(watcher);
    }

    /// <summary>Linked worktrees of the repositories under the roots, when they sit outside every root.</summary>
    private List<string> OutsideWorktrees(IEnumerable<string> solutions)
    {
        var found = new List<string>();
        foreach (var top in solutions.Select(s => GitRepo.TopLevel(Path.GetDirectoryName(s)!)).Where(t => t is not null).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var tree in GitRepo.Worktrees(top!).Where(w => !w.IsMain))
            {
                if (Directory.Exists(tree.Path) && !_roots.Any(r => IndexLocator.IsUnder(tree.Path, r)) && !found.Contains(tree.Path, StringComparer.OrdinalIgnoreCase))
                    found.Add(tree.Path);
            }
        }

        return found;
    }

    /// <summary>Scans every root and brings every solution up to date. Cheap when nothing changed.</summary>
    public async Task<IReadOnlyList<SolutionRun>> ReconcileAllAsync()
    {
        await _work.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                Raise(new IndexEvent(IndexEventKind.ScanStarted, null, null, null));
                var found = _roots.SelectMany(RootScanner.FindSolutions).ToList();
                // Worktrees of those repositories that live elsewhere share the database, so their unchanged files cost nothing.
                foreach (var tree in OutsideWorktrees(found.ToList()))
                {
                    Watch(tree);
                    found.AddRange(RootScanner.FindSolutions(tree));
                }

                // A chat may work outside every root; its solutions are listed and indexed too.
                foreach (var folder in ActiveTops().Where(t => !_roots.Any(r => IndexLocator.IsUnder(t, r)) && Directory.Exists(t)))
                {
                    Watch(folder);
                    found.AddRange(RootScanner.FindSolutions(folder));
                }

                found = found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                // Every solution is listed, then counted, before the first one is parsed. A known one keeps its numbers.
                foreach (var solution in found)
                    _progress.TryAdd(solution, new SolutionProgress(solution, SolutionState.Queued, 0, -1));

                foreach (var solution in found)
                    Count(solution);

                var runs = new List<SolutionRun>();
                var queue = found.ToList();
                while (queue.Count > 0)
                {
                    // Asked again before each one, so a chat that arrives mid-pass goes next.
                    var scopes = Scopes();
                    var next = queue.FirstOrDefault(s => InScope(s, scopes));
                    if (next is null)
                    {
                        foreach (var waiting in queue)
                            Defer(waiting, []);

                        break;
                    }

                    queue.Remove(next);
                    RecordHead(next);
                    if (IndexOne(next, TakeForced(next)) is { } result)
                        runs.Add(new SolutionRun(next, result));
                }

                SweepDatabases();
                return (IReadOnlyList<SolutionRun>)runs;
            });
        }
        finally
        {
            _work.Release();
        }
    }

    /// <summary>Tells the coordinator a path changed. Work starts after the debounce; the call itself never blocks.</summary>
    public void NotifyChanged(string path)
    {
        if (_disposed || IsNoise(path))
            return;

        lock (_gate)
        {
            if (IsHeadFile(path))
                _headChanges.Add(path);
            else
                _pending.Add(path);

            _timer ??= new Timer(_ => _ = ProcessPendingAsync(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Processes queued changes now. Returns when they are indexed (immediately while paused).</summary>
    public Task FlushAsync() => ProcessPendingAsync();

    public void Pause()
    {
        _paused = true;
        Raise(new IndexEvent(IndexEventKind.Paused, null, null, null));
    }

    public void Resume()
    {
        _paused = false;
        Raise(new IndexEvent(IndexEventKind.Resumed, null, null, null));
        _ = Task.Run(DrainWaitingAsync);
        lock (_gate)
        {
            if (_pending.Count + _headChanges.Count > 0)
                (_timer ??= new Timer(_ => _ = ProcessPendingAsync(), null, Timeout.Infinite, Timeout.Infinite)).Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Indexes an open editor buffer's text and holds it, so a later pass over other files does not put the disk content back.
    /// A pass that finds the file saved with the same text keeps it; <see cref="DropBuffer"/> releases the hold.
    /// </summary>
    public bool PushBuffer(string solution, string path, string text)
    {
        var full = Path.GetFullPath(solution);
        lock (_gate)
            _buffers[BufferKey(full, path)] = text;

        try
        {
            return WriterFor(full).IndexBuffer(full, path, text);
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        {
            Raise(new IndexEvent(IndexEventKind.Error, full, null, ex.Message));
            return false;
        }
    }

    /// <summary>Stops holding a buffer; the next pass over the file reads it from disk.</summary>
    public void DropBuffer(string solution, string path)
    {
        lock (_gate)
            _buffers.Remove(BufferKey(Path.GetFullPath(solution), path));
    }

    private static string BufferKey(string solution, string path) => solution + "\0" + Path.GetFullPath(path);

    private void ReapplyBuffers(string solution, CodeIndex writer)
    {
        KeyValuePair<string, string>[] held;
        lock (_gate)
            held = _buffers.Where(b => b.Key.StartsWith(solution + "\0", StringComparison.OrdinalIgnoreCase)).ToArray();

        foreach (var (key, text) in held)
            writer.IndexBuffer(solution, key[(solution.Length + 1)..], text);
    }

    /// <summary>True while an indexing pass is running.</summary>
    public bool IsBusy => _work.CurrentCount == 0;

    /// <summary>The folders scanned for solutions.</summary>
    public IReadOnlyList<string> Roots => _roots;

    /// <summary>Changed files and head changes queued for the next pass.</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _pending.Count + _headChanges.Count;
        }
    }

    // What the last pass over each solution left. Reading a database opens and migrates it, which waits on a running pass.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Completeness> _completeness = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How complete the index is for a solution: from memory once a pass has indexed it, else read from its database.
    /// </summary>
    public Completeness Completeness(string solutionPath) =>
        _completeness.TryGetValue(Path.GetFullPath(solutionPath), out var known) ? known : Query(solutionPath, string.Empty, 0).Completeness;

    /// <summary>
    /// Parses every file of an indexed solution again, whatever its size and time say. Null when the solution is not one the coordinator
    /// knows or the pass failed (the failure is also raised as an event).
    /// </summary>
    public async Task<IndexRunResult?> ReindexAsync(string solution)
    {
        var full = Path.GetFullPath(solution);
        if (!Solutions.Contains(full, StringComparer.OrdinalIgnoreCase))
            return null;

        await _work.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var force = WriterFor(full).FilesOfSolution(full).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return IndexOne(full, force);
            });
        }
        finally
        {
            _work.Release();
        }
    }

    /// <summary>Answers from a read connection of its own, so a running index pass never delays it.</summary>
    public QueryResult Query(string solutionPath, string text, int limit)
    {
        using var index = CodeIndex.Open(IndexLocator.DatabasePath(Path.GetFullPath(solutionPath), _indexDirectory), _triage);
        return index.Query(solutionPath, text, limit);
    }

    public void Dispose()
    {
        _disposed = true;
        if (_active is not null)
            _active.Changed -= OnActiveChanged;

        foreach (var watcher in _watchers)
            watcher.Dispose();

        _timer?.Dispose();
        _work.Wait(TimeSpan.FromSeconds(10));
        foreach (var writer in _writers.Values)
            writer.Dispose();

        _work.Dispose();
    }

    // Removes what no longer serves anything: the old one-database-per-root files, the rows of solutions whose file is gone,
    // and a database left with none.
    private void SweepDatabases()
    {
        foreach (var root in _roots)
            DeleteDatabase(IndexLocator.DatabasePathForFolder(root, _indexDirectory));

        var folder = Path.GetDirectoryName(IndexLocator.DatabasePathForFolder("sweep", _indexDirectory))!;
        if (!Directory.Exists(folder))
            return;

        foreach (var database in Directory.EnumerateFiles(folder, "*.db"))
        {
            try
            {
                if (CodeIndex.PruneMissingSolutions(database))
                    DeleteDatabase(database);
            }
            catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
            {
                // In use by another process or unreadable: the next pass tries again.
                Raise(new IndexEvent(IndexEventKind.Error, null, null, ex.Message));
            }
        }

        foreach (var solution in _progress.Keys.Where(s => !File.Exists(s)).ToList())
        {
            ForgetSolution(solution);
            _completeness.TryRemove(solution, out _);
            _progress.TryRemove(solution, out _);
        }
    }

    private void DeleteDatabase(string database)
    {
        lock (_gate)
        {
            if (_writers.Remove(database, out var writer))
                writer.Dispose();
        }

        if (!File.Exists(database))
            return;

        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var folder = Path.GetDirectoryName(database)!;
            foreach (var file in Directory.EnumerateFiles(folder, Path.GetFileName(database) + "*").ToList())
                File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Raise(new IndexEvent(IndexEventKind.Error, null, null, ex.Message));
        }
    }

    private async Task ProcessPendingAsync()
    {
        if (_paused || _disposed)
            return;

        await _work.WaitAsync();
        try
        {
            string[] paths;
            string[] heads;
            lock (_gate)
            {
                if (_paused || _disposed)
                    return;

                paths = [.. _pending];
                heads = [.. _headChanges];
                _pending.Clear();
                _headChanges.Clear();
            }

            if (paths.Length + heads.Length == 0)
                return;

            await Task.Run(() => ProcessChanges(paths, heads));
        }
        catch (Exception ex)
        {
            // Background boundary: report the failure instead of losing it in an unobserved task.
            Raise(new IndexEvent(IndexEventKind.Error, null, null, ex.Message));
        }
        finally
        {
            _work.Release();
        }
    }

    private void ProcessChanges(string[] paths, string[] heads)
    {
        var solutions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var force = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in paths)
        {
            if (IsSolutionFile(path))
            {
                if (File.Exists(path))
                    solutions.Add(Path.GetFullPath(path));
                else
                    ForgetSolution(path);

                continue;
            }

            foreach (var (solution, folders) in Snapshot())
            {
                if (folders.Any(f => IndexLocator.IsUnder(path, f)))
                    solutions.Add(solution);
            }
        }

        foreach (var head in heads)
            CollectHeadChange(head, solutions, force);

        var scopes = Scopes();
        foreach (var solution in solutions)
        {
            if (!InScope(solution, scopes))
            {
                Defer(solution, force);
                continue;
            }

            RecordHead(solution);
            force.UnionWith(TakeForced(solution));
            IndexOne(solution, force);
        }
    }

    private readonly IActiveFolders? _active;

    // Solutions no active chat works in, each with the files to parse again whatever their size and time say.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> _waiting = new(StringComparer.OrdinalIgnoreCase);

    // The repository or worktree of each active chat.
    private List<string> ActiveTops() =>
        _active?.Folders.Select(f => (Directory.Exists(f) ? GitRepo.TopLevel(f) : null) ?? f).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];

    // Empty means everything: no chat is active, or none works where there is a solution.
    private List<string> Scopes() => ActiveTops().Where(top => _progress.Keys.Any(s => IndexLocator.IsUnder(s, top))).ToList();

    private static bool InScope(string solution, List<string> scopes) => scopes.Count == 0 || scopes.Any(s => IndexLocator.IsUnder(solution, s));

    private void Defer(string solution, IReadOnlyCollection<string> force)
    {
        var held = _waiting.GetOrAdd(solution, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (held)
            held.UnionWith(force);

        var known = _progress.GetValueOrDefault(solution);
        _progress[solution] = new SolutionProgress(solution, SolutionState.Waiting, known?.FilesIndexed ?? 0, known?.FilesTotal ?? -1);
    }

    private HashSet<string> TakeForced(string solution) =>
        _waiting.TryRemove(solution, out var held) ? held : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Indexes what was waiting and is in scope now. Returns when that is done (immediately while paused).</summary>
    public async Task DrainWaitingAsync()
    {
        if (_paused || _disposed || _waiting.IsEmpty)
            return;

        await _work.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                while (!_paused && !_disposed)
                {
                    var scopes = Scopes();
                    var next = _waiting.Keys.Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault(s => InScope(s, scopes));
                    if (next is null)
                        return;

                    var force = TakeForced(next);
                    RecordHead(next);
                    IndexOne(next, force);
                }
            });
        }
        finally
        {
            _work.Release();
        }
    }

    // A chat in a folder not scanned yet needs a scan; otherwise only what waits can be affected.
    private void OnActiveChanged()
    {
        if (_disposed)
            return;

        var unscanned = ActiveTops().Any(t => Directory.Exists(t) && !_roots.Any(r => IndexLocator.IsUnder(t, r)) && !_progress.Keys.Any(s => IndexLocator.IsUnder(s, t)));
        _ = Task.Run(async () =>
        {
            if (unscanned)
                await ReconcileAllAsync();
            else
                await DrainWaitingAsync();
        });
    }

    /// <summary>A branch switch or pull moved <c>HEAD</c>: index the files that differ, in every solution of that repository.</summary>
    private void CollectHeadChange(string headFile, HashSet<string> solutions, HashSet<string> force)
    {
        var gitFolder = Path.GetDirectoryName(headFile)!;
        var isMainHead = Path.GetFileName(gitFolder).Equals(".git", StringComparison.OrdinalIgnoreCase);
        var repoFolder = isMainHead ? Path.GetDirectoryName(gitFolder)! : null;

        if (repoFolder is null)
        {
            // HEAD of a submodule (under .git/modules): reconcile every known solution.
            foreach (var (solution, _) in Snapshot())
                solutions.Add(solution);

            return;
        }

        var top = GitRepo.TopLevel(repoFolder) ?? repoFolder;
        var newHead = GitRepo.Head(top);
        string? oldHead;
        lock (_gate)
            _heads.TryGetValue(top, out oldHead);

        if (newHead is not null && oldHead is not null && oldHead != newHead)
        {
            foreach (var file in GitRepo.ChangedFiles(top, oldHead, newHead))
                force.Add(file);
        }

        if (newHead is not null)
        {
            lock (_gate)
                _heads[top] = newHead;
        }

        foreach (var (solution, _) in Snapshot())
        {
            if (IndexLocator.IsUnder(solution, top))
                solutions.Add(solution);
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SolutionProgress> _progress = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every solution found so far with how far it is. Read from memory, so it answers while a pass runs.</summary>
    public IReadOnlyList<SolutionProgress> Progress => _progress.Values.OrderBy(p => p.Solution, StringComparer.OrdinalIgnoreCase).ToList();

    private static bool IsSolutionFailure(Exception ex) =>
        ex is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException or System.Xml.XmlException;

    private void Count(string solution)
    {
        if (_progress.TryGetValue(solution, out var known) && known.FilesTotal >= 0)
            return;

        try
        {
            var total = WriterFor(solution).FilesOfSolution(solution).Count;
            _progress[solution] = new SolutionProgress(solution, SolutionState.Queued, 0, total);
        }
        catch (Exception ex) when (IsSolutionFailure(ex))
        {
            _progress[solution] = new SolutionProgress(solution, SolutionState.Failed, 0, -1);
            Raise(new IndexEvent(IndexEventKind.Error, solution, null, ex.Message));
        }
    }

    private IndexRunResult? IndexOne(string solution, IReadOnlySet<string>? force)
    {
        try
        {
            var writer = WriterFor(solution);
            var result = writer.IndexSolution(solution, int.MaxValue, force, _keySource, (done, total) => _progress[solution] = new SolutionProgress(solution, SolutionState.Indexing, done, total));
            ReapplyBuffers(solution, writer);
            var completeness = writer.Query(solution, string.Empty, 0).Completeness;
            _completeness[Path.GetFullPath(solution)] = completeness;
            _progress[solution] = new SolutionProgress(solution, SolutionState.Done, completeness.FilesIndexed, completeness.FilesTotal);
            lock (_gate)
                _projectFolders[solution] = SolutionReader.ReadProjects(solution).Select(p => Path.GetDirectoryName(p)!).Append(Path.GetDirectoryName(solution)!).ToList();

            Raise(new IndexEvent(IndexEventKind.SolutionIndexed, solution, result, null));
            return result;
        }
        catch (Exception ex) when (IsSolutionFailure(ex))
        {
            var last = _progress.GetValueOrDefault(solution);
            _progress[solution] = new SolutionProgress(solution, SolutionState.Failed, last?.FilesIndexed ?? 0, last?.FilesTotal ?? -1);
            Raise(new IndexEvent(IndexEventKind.Error, solution, null, ex.Message));
            return null;
        }
    }

    private CodeIndex WriterFor(string solution)
    {
        var path = IndexLocator.DatabasePath(solution, _indexDirectory);
        lock (_gate)
        {
            if (!_writers.TryGetValue(path, out var writer))
                _writers[path] = writer = CodeIndex.Open(path, _triage);

            return writer;
        }
    }

    /// <summary>Remembers the commit a repository was at when its solutions were last indexed.</summary>
    private void RecordHead(string solution)
    {
        var folder = Path.GetDirectoryName(solution)!;
        var top = GitRepo.TopLevel(folder);
        if (top is null)
            return;

        lock (_gate)
        {
            if (_heads.ContainsKey(top))
                return;
        }

        var head = GitRepo.Head(top);
        if (head is not null)
        {
            lock (_gate)
                _heads[top] = head;
        }
    }

    private void ForgetSolution(string solution)
    {
        lock (_gate)
            _projectFolders.Remove(Path.GetFullPath(solution));
    }

    private List<(string Solution, List<string> Folders)> Snapshot()
    {
        lock (_gate)
            return _projectFolders.Select(p => (p.Key, p.Value.ToList())).ToList();
    }

    private static bool IsSolutionFile(string path) =>
        path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);

    private static bool IsHeadFile(string path) =>
        Path.GetFileName(path).Equals("HEAD", StringComparison.Ordinal)
        && path.Split('\\', '/').Contains(".git", StringComparer.OrdinalIgnoreCase);

    /// <summary>Build output, packages and git internals other than HEAD never change what is indexed.</summary>
    private static bool IsNoise(string path)
    {
        if (IsHeadFile(path))
            return false;

        return path.Split('\\', '/').Any(segment => SolutionReader.SkippedFolders.Contains(segment, StringComparer.OrdinalIgnoreCase));
    }

    private void Raise(IndexEvent change)
    {
        try
        {
            Changed?.Invoke(change);
        }
        catch (Exception)
        {
            // A subscriber's failure must not stop indexing.
        }
    }
}
