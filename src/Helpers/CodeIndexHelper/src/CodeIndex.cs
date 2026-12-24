using System.Security.Cryptography;
using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// The code index for one root: SQLite in WAL mode with FTS5 ranking. Layer 0 (solution, project and file
/// lists) is committed first so queries work at once; layer 1 (syntax symbols) fills in file by file,
/// one transaction per file, so a query never waits for the whole solution.
/// </summary>
public sealed class CodeIndex : IDisposable
{
    // Schema: the CodeIndexSchema migration in Data/Database.Sqlite. Connection, transactions and migrations are EF's.
    private readonly AiDevDbContext _db;
    private readonly SqliteConnection _connection;
    private readonly SecretScanner _scanner;

    private CodeIndex(AiDevDbContext db, ISecretTriage? triage)
    {
        _db = db;
        _connection = (SqliteConnection)db.Database.GetDbConnection();
        _scanner = new SecretScanner(triage);
    }

    /// <summary>The scanner this index uses, with its triage, so responses are scanned the way the index was.</summary>
    public SecretScanner Scanner => _scanner;

    /// <param name="databasePath">The SQLite file.</param>
    /// <param name="triage">Optional second opinion for ambiguous secret candidates; without one every candidate is redacted.</param>
    public static CodeIndex Open(string databasePath, ISecretTriage? triage = null)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        var full = Path.GetFullPath(databasePath);
        // Cutover (decision 7): a file the raw store wrote has no EF history. It is rebuilt from source, not migrated.
        if (IsRawStore(full))
            DeleteDatabaseFiles(full);

        var options = SqliteContextFactory.Options(full);
        // Migrations and ANALYZE need the write lock and take seconds on a large file: once per file in this process.
        if (!File.Exists(full) || !Initialized.ContainsKey(full))
        {
            var initializer = new DatabaseInitializer(SqliteContextFactory.Factory(full), new DatabaseLocation(full), NullLogger<DatabaseInitializer>.Instance);
            initializer.InitializeAsync().GetAwaiter().GetResult();
            Initialized[full] = true;
        }

        var db = new AiDevDbContext(options);
        // Raw SQL below runs on this connection directly, so it stays open for the index's lifetime.
        db.Database.OpenConnection();
        Execute((SqliteConnection)db.Database.GetDbConnection(), "PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
        return new CodeIndex(db, triage);
    }

    /// <summary>
    /// Removes the solutions whose file is gone, with the rows only they used. True when the database holds no solution that
    /// still exists, so the caller can delete it. False when it does, and also when the file is not an index.
    /// </summary>
    public static bool PruneMissingSolutions(string databasePath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        connection.Open();
        if (Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'solutions'") == 0)
            return false;

        var paths = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT path FROM solutions";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                paths.Add(reader.GetString(0));
        }

        var missing = paths.Where(p => !File.Exists(p)).ToList();
        if (missing.Count == paths.Count)
            return true;

        if (missing.Count == 0)
            return false;

        Execute(connection, "PRAGMA foreign_keys=ON;");
        using var transaction = connection.BeginTransaction();
        foreach (var path in missing)
            Execute(connection, "DELETE FROM solutions WHERE path = $p", ("$p", path));

        Execute(connection, "DELETE FROM symbols_fts WHERE rowid IN (SELECT id FROM symbols WHERE file_id NOT IN (SELECT file_id FROM solution_files))");
        Execute(connection, "DELETE FROM files WHERE id NOT IN (SELECT file_id FROM solution_files)");
        transaction.Commit();
        return false;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Initialized = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the file has the raw store's <c>solutions</c> table and no EF migration history.</summary>
    private static bool IsRawStore(string path)
    {
        if (!File.Exists(path))
            return false;

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        var hasSolutions = Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'solutions'") > 0;
        var hasHistory = Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'") > 0;
        return hasSolutions && !hasHistory;
    }

    private static void DeleteDatabaseFiles(string path)
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            if (File.Exists(file))
                File.Delete(file);
        }
    }

    /// <summary>Registers the solution (layer 0), then parses files that are new or changed (layer 1). <paramref name="maxFiles"/> caps the files parsed in this run.</summary>
    public IndexRunResult IndexSolution(string solutionPath, int maxFiles = int.MaxValue, IReadOnlySet<string>? force = null, ISymbolKeySource? keySource = null, Action<int, int>? progress = null)
    {
        var fullPath = Path.GetFullPath(solutionPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException(Strings.Format("SolutionNotFound", fullPath), fullPath);

        var solutionId = RegisterSolution(fullPath);

        int parsed = 0, skipped = 0, hashed = 0, reused = 0, bridged = 0, seen = 0;
        var listed = FilesOf(solutionId);
        foreach (var (fileId, path, knownHash, indexed, knownSize, knownTicks) in listed)
        {
            progress?.Invoke(seen++, listed.Count);
            FileInfo info;
            byte[] bytes;
            try
            {
                info = new FileInfo(path);
                if (indexed && info.Exists && info.Length == knownSize && info.LastWriteTimeUtc.Ticks == knownTicks && force?.Contains(path) != true)
                {
                    // Warm path: size and modification time match what was indexed, so the file is not even read.
                    skipped++;
                    continue;
                }

                bytes = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                continue;
            }

            hashed++;
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (indexed && string.Equals(hash, knownHash, StringComparison.Ordinal) && force?.Contains(path) != true)
            {
                Execute(_connection, "UPDATE files SET size = $z, mtime_ticks = $t WHERE id = $f", ("$z", bytes.Length), ("$t", info.LastWriteTimeUtc.Ticks), ("$f", fileId));
                skipped++;
                continue;
            }

            if (parsed >= maxFiles)
                break;

            // A file whose content another indexed file already has (a worktree's untouched files) is copied, not parsed.
            if (force?.Contains(path) != true && TryReuse(fileId, path, hash, bytes.Length, info.LastWriteTimeUtc.Ticks))
            {
                reused++;
                continue;
            }

            IReadOnlyList<SymbolKeyHint>? hints = null;
            if (keySource is not null && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    hints = keySource.GetKeys(fullPath, path);
                }
                catch (Exception)
                {
                    // The source is another component (the IDE bridge) that can fail in ways we cannot list; ask once, then keep the syntax keys for the rest of the run.
                    keySource = null;
                }
            }

            if (hints is not null)
                bridged++;

            StoreFile(fileId, path, hash, bytes.Length, info.LastWriteTimeUtc.Ticks, System.Text.Encoding.UTF8.GetString(bytes), hints);
            parsed++;
        }

        return new IndexRunResult(parsed, skipped, hashed, reused, bridged);
    }

    /// <summary>
    /// Indexes the text of an open, unsaved editor buffer in place of the file on disk. False when the file is not part of the solution.
    /// The record keeps no size or modification time, so the next disk run compares the file's hash: it keeps the record when the
    /// file now holds the same text (saved) and replaces it with the disk content otherwise (buffer closed or reverted).
    /// </summary>
    public bool IndexBuffer(string solutionPath, string filePath, string text)
    {
        var solutionId = RegisterSolution(Path.GetFullPath(solutionPath));
        var full = Path.GetFullPath(filePath);
        foreach (var (fileId, path, _, _, _, _) in FilesOf(solutionId))
        {
            if (!string.Equals(path, full, StringComparison.OrdinalIgnoreCase))
                continue;

            var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            StoreFile(fileId, path, hash, -1, -1, text);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Brings the index in line with the open editor buffers: indexes each dirty buffer, and re-reads from disk every file that held a
    /// buffer record before but is no longer dirty (saved elsewhere, reverted or closed). Returns the buffers indexed.
    /// </summary>
    public int SyncBuffers(string solutionPath, IReadOnlyList<(string Path, string Text)> dirty, ISymbolKeySource? keySource = null)
    {
        var solutionId = RegisterSolution(Path.GetFullPath(solutionPath));
        var dirtyPaths = dirty.Select(d => Path.GetFullPath(d.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stale = FilesOf(solutionId)
            .Where(f => f.Indexed && f.Size == -1 && f.Ticks == -1 && !dirtyPaths.Contains(f.Path))
            .Select(f => f.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stale.Count > 0)
            IndexSolution(solutionPath, int.MaxValue, stale, keySource);

        var indexed = 0;
        foreach (var (path, text) in dirty)
        {
            if (IndexBuffer(solutionPath, path, text))
                indexed++;
        }

        return indexed;
    }

    /// <summary>The full path of every file the index holds for a solution.</summary>
    public IReadOnlyList<string> FilesOfSolution(string solutionPath) =>
        FilesOf(RegisterSolution(Path.GetFullPath(solutionPath))).Select(f => f.Path).ToList();

    /// <summary>The files this index holds for a solution that the base ref changes: re-parsed whatever their size and time say.</summary>
    public IndexRunResult RefreshFromBase(string solutionPath, IReadOnlySet<string> changedPaths, ISymbolKeySource? keySource = null) =>
        IndexSolution(solutionPath, int.MaxValue, changedPaths, keySource);

    /// <summary>Copies the records of an already indexed file with the same content and extension to this file. False when there is none.</summary>
    private bool TryReuse(long fileId, string path, string hash, int size, long mtimeTicks)
    {
        long? donor = null;
        using (var find = _connection.CreateCommand())
        {
            find.CommandText = "SELECT id, path FROM files WHERE hash = $h AND indexed_utc IS NOT NULL AND id <> $f ORDER BY id";
            find.Parameters.AddWithValue("$h", hash);
            find.Parameters.AddWithValue("$f", fileId);
            using var reader = find.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(Path.GetExtension(reader.GetString(1)), Path.GetExtension(path), StringComparison.OrdinalIgnoreCase))
                {
                    donor = reader.GetInt64(0);
                    break;
                }
            }
        }

        if (donor is null)
            return false;

        var rows = new List<(string Key, long Exact, string Name, string Kind, string Signature, object Summary, long Line, string NameWords, string Sig, string Sum, string Text)>();
        using (var read = _connection.CreateCommand())
        {
            read.CommandText = "SELECT s.key, s.key_exact, s.name, s.kind, s.signature, s.summary, s.line, x.name_words, x.signature, x.summary, x.text FROM symbols s JOIN symbols_fts x ON x.rowid = s.id WHERE s.file_id = $d";
            read.Parameters.AddWithValue("$d", donor.Value);
            using var reader = read.ExecuteReader();
            while (reader.Read())
                rows.Add((reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? DBNull.Value : reader.GetString(5), reader.GetInt64(6), reader.GetString(7), reader.GetString(8), reader.GetString(9), reader.GetString(10)));
        }

        var findings = new List<(long Line, string Rule)>();
        using (var read = _connection.CreateCommand())
        {
            read.CommandText = "SELECT line, rule_id FROM findings WHERE file_id = $d";
            read.Parameters.AddWithValue("$d", donor.Value);
            using var reader = read.ExecuteReader();
            while (reader.Read())
                findings.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        var edges = new List<(string Kind, object FromKey, string FromName, string ToName, long Line)>();
        using (var read = _connection.CreateCommand())
        {
            read.CommandText = "SELECT kind, from_key, from_name, to_name, line FROM edges WHERE file_id = $d";
            read.Parameters.AddWithValue("$d", donor.Value);
            using var reader = read.ExecuteReader();
            while (reader.Read())
                edges.Add((reader.GetString(0), reader.IsDBNull(1) ? DBNull.Value : reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4)));
        }

        var pathWords = NameTokenizer.Join(string.Join(' ', path.Split('\\', '/').TakeLast(3)));
        var donorWidth = donor.Value.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        using var transaction = _db.Database.BeginTransaction();
        Execute(_connection, "DELETE FROM symbols_fts WHERE rowid IN (SELECT id FROM symbols WHERE file_id = $f)", ("$f", fileId));
        Execute(_connection, "DELETE FROM symbols WHERE file_id = $f", ("$f", fileId));
        Execute(_connection, "DELETE FROM findings WHERE file_id = $f", ("$f", fileId));
        foreach (var (line, rule) in findings)
            Execute(_connection, "INSERT INTO findings(file_id, line, rule_id) VALUES ($f, $l, $r)", ("$f", fileId), ("$l", line), ("$r", rule));

        Execute(_connection, "DELETE FROM edges WHERE file_id = $f", ("$f", fileId));
        foreach (var edge in edges)
            Execute(_connection, "INSERT INTO edges(file_id, kind, from_key, from_name, to_name, line) VALUES ($f, $k, $fk, $fn, $tn, $l)", ("$f", fileId), ("$k", edge.Kind), ("$fk", edge.FromKey), ("$fn", edge.FromName), ("$tn", edge.ToName), ("$l", edge.Line));

        foreach (var row in rows)
        {
            // Literal and config keys carry the file id; point them at this file.
            var key = row.Kind is "literal" or "config" ? $"{row.Key[0]}:{fileId}{row.Key[(2 + donorWidth)..]}" : row.Key;
            Execute(
                _connection,
                "INSERT INTO symbols(file_id, key, key_exact, name, kind, signature, summary, line) VALUES ($f, $k, $e, $n, $kind, $sig, $sum, $line)",
                ("$f", fileId), ("$k", key), ("$e", row.Exact), ("$n", row.Name), ("$kind", row.Kind), ("$sig", row.Signature), ("$sum", row.Summary), ("$line", row.Line));
            Execute(
                _connection,
                "INSERT INTO symbols_fts(rowid, name_words, path_words, signature, summary, text) VALUES (last_insert_rowid(), $nw, $pw, $sig, $sum, $text)",
                ("$nw", row.NameWords), ("$pw", pathWords), ("$sig", row.Sig), ("$sum", row.Sum), ("$text", row.Text));
        }

        Execute(_connection, "UPDATE files SET hash = $h, size = $z, mtime_ticks = $m, indexed_utc = $t WHERE id = $f", ("$h", hash), ("$z", size), ("$m", mtimeTicks), ("$t", DateTime.UtcNow.ToString("O")), ("$f", fileId));
        transaction.Commit();
        return true;
    }

    /// <summary>Ranked symbols for a text query, scoped to a solution. Scanned again on the way out.</summary>
    public QueryResult Query(string solutionPath, string text, int limit) => _scanner.Redact(QueryRaw(solutionPath, text, limit));

    /// <summary>As <see cref="Query"/> but not scanned on the way out: for callers inside the library that scan the final result themselves and need exact paths to look things up.</summary>
    internal QueryResult QueryRaw(string solutionPath, string text, int limit)
    {
        var solutionId = FindSolution(Path.GetFullPath(solutionPath));
        if (solutionId is null)
            return new QueryResult([], new Completeness(IndexLayer.None, 0, 0, 0));

        var completeness = CompletenessOf(solutionId.Value);
        var words = NameTokenizer.QueryWords(text).ToList();
        if (words.Count == 0 || limit <= 0)
            return new QueryResult([], completeness);

        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT s.key, s.key_exact, s.name, s.kind, s.signature, s.summary, f.path, s.line, -bm25(symbols_fts, 10.0, 2.0, 1.0, 3.0, 1.5) AS score
            FROM symbols_fts
            JOIN symbols s ON s.id = symbols_fts.rowid
            JOIN files f ON f.id = s.file_id
            WHERE symbols_fts MATCH $match
              AND s.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $solution)
            ORDER BY bm25(symbols_fts, 10.0, 2.0, 1.0, 3.0, 1.5), s.name, s.key
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$match", string.Join(" OR ", words.Select(w => $"\"{w}\"*")));
        command.Parameters.AddWithValue("$solution", solutionId.Value);
        command.Parameters.AddWithValue("$limit", limit);

        return new QueryResult(ReadHits(command), completeness);
    }

    /// <summary>The symbols stored under these documentation comment IDs (a key can repeat across partial classes).</summary>
    public IReadOnlyList<SymbolHit> FindByKeys(string solutionPath, IReadOnlyCollection<string> keys) => Scrub(FindByKeysRaw(solutionPath, keys));

    internal IReadOnlyList<SymbolHit> FindByKeysRaw(string solutionPath, IReadOnlyCollection<string> keys)
    {
        var solutionId = FindSolution(Path.GetFullPath(solutionPath));
        if (solutionId is null || keys.Count == 0)
            return [];

        using var command = _connection.CreateCommand();
        var names = keys.Select((_, i) => "$k" + i).ToList();
        var inList = string.Join(", ", names);
        command.CommandText = SelectSymbols + $" WHERE s.key IN ({inList}) AND s.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $solution) ORDER BY s.key, s.line";
        command.Parameters.AddWithValue("$solution", solutionId.Value);
        foreach (var (name, key) in names.Zip(keys))
            command.Parameters.AddWithValue(name, key);

        return ReadHits(command);
    }

    /// <summary>The members declared directly in a type, by its key (a "T:" ID).</summary>
    public IReadOnlyList<SymbolHit> MembersOf(string solutionPath, string typeKey) => Scrub(MembersOfRaw(solutionPath, typeKey));

    internal IReadOnlyList<SymbolHit> MembersOfRaw(string solutionPath, string typeKey)
    {
        var solutionId = FindSolution(Path.GetFullPath(solutionPath));
        if (solutionId is null || !typeKey.StartsWith("T:", StringComparison.Ordinal))
            return [];

        var prefix = typeKey[2..] + ".";
        using var command = _connection.CreateCommand();
        command.CommandText = SelectSymbols + " WHERE s.kind NOT IN ('literal', 'config') AND substr(s.key, 3, $length) = $prefix AND s.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $solution) ORDER BY s.line, s.key";
        command.Parameters.AddWithValue("$length", prefix.Length);
        command.Parameters.AddWithValue("$prefix", prefix);
        command.Parameters.AddWithValue("$solution", solutionId.Value);

        // Keep direct members: what follows the prefix, before any parameter list, has no further dot.
        return ReadHits(command).Where(h => !MemberRemainder(h.Key, prefix.Length).Contains('.')).ToList();
    }

    private const int RelatedPerRelation = 4;

    /// <summary>
    /// Types linked to a type by base lists, DI registrations and tests, resolved by simple name against this
    /// solution's types. A test class is linked both ways. A name that matches several types links to each.
    /// </summary>
    internal IReadOnlyList<RelatedSymbol> RelatedRaw(string solutionPath, string key, string name)
    {
        var solutionId = FindSolution(Path.GetFullPath(solutionPath));
        if (solutionId is null || !key.StartsWith("T:", StringComparison.Ordinal))
            return [];

        var related = new List<RelatedSymbol>();
        // Outgoing: this type's base types, and the subjects of this test class.
        related.AddRange(TypesNamedBy(solutionId.Value, "SELECT to_name FROM edges WHERE kind = 'base' AND from_key = $key AND file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s)", key, name, "BaseOf"));
        related.AddRange(TypesNamedBy(solutionId.Value, "SELECT to_name FROM edges WHERE kind = 'tests' AND from_key = $key AND file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s)", key, name, "TestedBy"));
        // Incoming: types that derive from this one, what DI registers for it or as it, and the tests that name it.
        related.AddRange(TypesByKeysFrom(solutionId.Value, "SELECT DISTINCT from_key FROM edges WHERE kind = 'base' AND to_name = $name AND from_key IS NOT NULL AND file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s)", name, "Derives"));
        related.AddRange(TypesNamedBy(solutionId.Value, "SELECT to_name FROM edges WHERE kind = 'di' AND from_name = $name AND to_name <> $name AND file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s)", key, name, "Implementation"));
        related.AddRange(TypesNamedBy(solutionId.Value, "SELECT from_name FROM edges WHERE kind = 'di' AND to_name = $name AND from_name <> $name AND file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s)", key, name, "Service"));
        related.AddRange(TypesByKeysFrom(solutionId.Value, "SELECT DISTINCT from_key FROM edges WHERE kind = 'tests' AND to_name = $name AND from_key IS NOT NULL AND file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s)", name, "Tests"));
        return related.Where(r => r.Hit.Key != key).ToList();
    }

    private List<RelatedSymbol> TypesNamedBy(long solutionId, string edgeSql, string key, string name, string relation)
    {
        var names = new List<string>();
        using (var command = _connection.CreateCommand())
        {
            command.CommandText = edgeSql;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$s", solutionId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                names.Add(reader.GetString(0));
        }

        return names.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(n => TypesWithName(solutionId, n)).Take(RelatedPerRelation).Select(h => new RelatedSymbol(h, relation)).ToList();
    }

    private List<RelatedSymbol> TypesByKeysFrom(long solutionId, string edgeSql, string name, string relation)
    {
        var keys = new List<string>();
        using (var command = _connection.CreateCommand())
        {
            command.CommandText = edgeSql;
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$s", solutionId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                keys.Add(reader.GetString(0));
        }

        return keys.Take(RelatedPerRelation).SelectMany(k => FindByKeysRaw(SolutionPathOf(solutionId), [k])).Select(h => new RelatedSymbol(h, relation)).ToList();
    }

    private string SolutionPathOf(long solutionId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT path FROM solutions WHERE id = $s";
        command.Parameters.AddWithValue("$s", solutionId);
        return (string)command.ExecuteScalar()!;
    }

    private List<SymbolHit> TypesWithName(long solutionId, string name)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = SelectSymbols + " WHERE s.name = $name COLLATE NOCASE AND s.kind IN ('class', 'interface', 'struct', 'record', 'record-struct', 'enum') AND s.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s) ORDER BY s.key";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$s", solutionId);
        return ReadHits(command);
    }

    /// <summary>The declaration nearest above a line in a file; used to link a literal to the code that holds it.</summary>
    public SymbolHit? NearestDeclaration(string solutionPath, string filePath, int line) =>
        NearestDeclarationRaw(solutionPath, filePath, line) is { } hit ? Scrub([hit])[0] : null;

    internal SymbolHit? NearestDeclarationRaw(string solutionPath, string filePath, int line)
    {
        var solutionId = FindSolution(Path.GetFullPath(solutionPath));
        if (solutionId is null)
            return null;

        using var command = _connection.CreateCommand();
        command.CommandText = SelectSymbols + " WHERE s.kind NOT IN ('literal', 'config') AND f.path = $path AND s.line <= $line AND s.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $solution) ORDER BY s.line DESC, s.id DESC LIMIT 1";
        command.Parameters.AddWithValue("$path", filePath);
        command.Parameters.AddWithValue("$line", line);
        command.Parameters.AddWithValue("$solution", solutionId.Value);
        return ReadHits(command).FirstOrDefault();
    }

    private IReadOnlyList<SymbolHit> Scrub(IReadOnlyList<SymbolHit> hits) =>
        _scanner.Redact(new QueryResult(hits, new Completeness(IndexLayer.None, 0, 0, 0))).Hits;

    private const string SelectSymbols = "SELECT s.key, s.key_exact, s.name, s.kind, s.signature, s.summary, f.path, s.line, 0.0 AS score FROM symbols s JOIN files f ON f.id = s.file_id";

    /// <summary>The text of a member key after the type prefix, without its parameter list.</summary>
    private static string MemberRemainder(string key, int prefixLength)
    {
        var rest = key[2..][prefixLength..];
        var open = rest.IndexOf('(');
        return open >= 0 ? rest[..open] : rest;
    }

    private static List<SymbolHit> ReadHits(SqliteCommand command)
    {
        var hits = new List<SymbolHit>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            hits.Add(new SymbolHit(reader.GetString(0), reader.GetInt64(1) != 0, reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetString(6), (int)reader.GetInt64(7), reader.GetDouble(8)));

        return hits;
    }

    /// <summary>Secret-like values kept out of the index for this solution: file, line and rule, never the value.</summary>
    public IReadOnlyList<IndexFinding> GetFindings(string solutionPath)
    {
        var solutionId = FindSolution(Path.GetFullPath(solutionPath));
        if (solutionId is null)
            return [];

        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT f.path, x.line, x.rule_id FROM findings x JOIN files f ON f.id = x.file_id WHERE x.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $s) ORDER BY f.path, x.line";
        command.Parameters.AddWithValue("$s", solutionId.Value);
        var findings = new List<IndexFinding>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            findings.Add(new IndexFinding(reader.GetString(0), (int)reader.GetInt64(1), reader.GetString(2)));

        return findings;
    }

    public void Dispose() => _db.Dispose();

    private long RegisterSolution(string solutionPath)
    {
        var projects = SolutionReader.ReadProjects(solutionPath);
        var sources = projects.Select(p => (Project: p, Files: ReadIndexableFiles(p))).ToList();

        using var transaction = _db.Database.BeginTransaction();
        Execute(_connection, "INSERT OR IGNORE INTO solutions(path) VALUES ($p)", ("$p", solutionPath));
        var solutionId = Scalar(_connection, "SELECT id FROM solutions WHERE path = $p", ("$p", solutionPath));
        Execute(_connection, "DELETE FROM projects WHERE solution_id = $s", ("$s", solutionId));
        Execute(_connection, "DELETE FROM solution_files WHERE solution_id = $s", ("$s", solutionId));

        foreach (var (project, files) in sources)
        {
            Execute(_connection, "INSERT INTO projects(solution_id, path) VALUES ($s, $p)", ("$s", solutionId), ("$p", project));
            foreach (var file in files)
            {
                Execute(_connection, "INSERT OR IGNORE INTO files(path) VALUES ($p)", ("$p", file));
                Execute(_connection, "INSERT OR IGNORE INTO solution_files(solution_id, file_id) SELECT $s, id FROM files WHERE path = $p", ("$s", solutionId), ("$p", file));
            }
        }

        // Files that no solution lists any more (deleted or moved) leave the index with their symbols.
        Execute(_connection, "DELETE FROM symbols_fts WHERE rowid IN (SELECT id FROM symbols WHERE file_id NOT IN (SELECT file_id FROM solution_files))");
        Execute(_connection, "DELETE FROM files WHERE id NOT IN (SELECT file_id FROM solution_files)");
        transaction.Commit();
        return solutionId;
    }

    /// <summary>A project's source files minus the never-read list and anything git ignores.</summary>
    private static List<string> ReadIndexableFiles(string projectPath)
    {
        var files = SolutionReader.ReadSourceFiles(projectPath).Where(f => !IndexFilter.IsExcluded(f)).ToList();
        var ignored = IndexFilter.GitIgnored(files, Path.GetDirectoryName(projectPath)!);
        return files.Where(f => !ignored.Contains(Path.GetFullPath(f))).ToList();
    }

    private List<(long Id, string Path, string? Hash, bool Indexed, long Size, long Ticks)> FilesOf(long solutionId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT f.id, f.path, f.hash, f.indexed_utc IS NOT NULL, COALESCE(f.size, -1), COALESCE(f.mtime_ticks, -1) FROM files f JOIN solution_files sf ON sf.file_id = f.id WHERE sf.solution_id = $s ORDER BY f.path";
        command.Parameters.AddWithValue("$s", solutionId);
        var rows = new List<(long, string, string?, bool, long, long)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt64(3) != 0, reader.GetInt64(4), reader.GetInt64(5)));

        return rows;
    }

    private void StoreFile(long fileId, string path, string hash, int size, long mtimeTicks, string source, IReadOnlyList<SymbolKeyHint>? hints = null)
    {
        // Literals, doc comments and config values enter the index only through the scanner inside the extractors.
        var extracted = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? ConfigExtractor.Extract(source, _scanner)
            : SyntaxSymbolExtractor.Extract(source, _scanner);
        if (hints is not null)
            extracted = extracted with { Symbols = SymbolKeys.Apply(extracted.Symbols, hints).Symbols };

        var pathWords = NameTokenizer.Join(string.Join(' ', path.Split('\\', '/').TakeLast(3)));

        using var transaction = _db.Database.BeginTransaction();
        Execute(_connection, "DELETE FROM symbols_fts WHERE rowid IN (SELECT id FROM symbols WHERE file_id = $f)", ("$f", fileId));
        Execute(_connection, "DELETE FROM symbols WHERE file_id = $f", ("$f", fileId));
        Execute(_connection, "DELETE FROM findings WHERE file_id = $f", ("$f", fileId));
        Execute(_connection, "DELETE FROM edges WHERE file_id = $f", ("$f", fileId));
        if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var edge in EdgeExtractor.Extract(source))
                Execute(_connection, "INSERT INTO edges(file_id, kind, from_key, from_name, to_name, line) VALUES ($f, $k, $fk, $fn, $tn, $l)", ("$f", fileId), ("$k", edge.Kind), ("$fk", (object?)edge.FromKey ?? DBNull.Value), ("$fn", edge.FromName), ("$tn", edge.ToName), ("$l", edge.Line));
        }

        foreach (var finding in extracted.Findings)
            Execute(_connection, "INSERT INTO findings(file_id, line, rule_id) VALUES ($f, $l, $r)", ("$f", fileId), ("$l", finding.Line), ("$r", finding.RuleId));

        foreach (var symbol in extracted.Symbols)
        {
            // Literal and config keys are made unique per file here.
            var key = symbol.Kind is "literal" or "config" ? $"{symbol.Key[0]}:{fileId}:{symbol.Key[2..]}" : symbol.Key;
            Execute(
                _connection,
                "INSERT INTO symbols(file_id, key, key_exact, name, kind, signature, summary, line) VALUES ($f, $k, $e, $n, $kind, $sig, $sum, $line)",
                ("$f", fileId), ("$k", key), ("$e", symbol.KeyExact ? 1 : 0), ("$n", symbol.Name), ("$kind", symbol.Kind), ("$sig", symbol.Signature), ("$sum", (object?)symbol.Summary ?? DBNull.Value), ("$line", symbol.Line));
            var nameWords = symbol.Kind == "literal" ? string.Empty : NameTokenizer.Join(symbol.Name);
            Execute(
                _connection,
                "INSERT INTO symbols_fts(rowid, name_words, path_words, signature, summary, text) VALUES (last_insert_rowid(), $nw, $pw, $sig, $sum, $text)",
                ("$nw", nameWords), ("$pw", pathWords), ("$sig", NameTokenizer.Join(symbol.Signature)), ("$sum", symbol.Kind is "literal" or "config" ? string.Empty : symbol.Text ?? string.Empty), ("$text", symbol.Kind is "literal" or "config" ? symbol.Text ?? string.Empty : string.Empty));
        }

        Execute(_connection, "UPDATE files SET hash = $h, size = $z, mtime_ticks = $m, indexed_utc = $t WHERE id = $f", ("$h", hash), ("$z", size), ("$m", mtimeTicks), ("$t", DateTime.UtcNow.ToString("O")), ("$f", fileId));
        transaction.Commit();
    }

    private long? FindSolution(string solutionPath)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id FROM solutions WHERE path = $p";
        command.Parameters.AddWithValue("$p", solutionPath);
        return command.ExecuteScalar() is long id ? id : null;
    }

    private Completeness CompletenessOf(long solutionId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*), COALESCE(SUM(f.indexed_utc IS NOT NULL), 0) FROM solution_files sf JOIN files f ON f.id = sf.file_id WHERE sf.solution_id = $s";
        command.Parameters.AddWithValue("$s", solutionId);
        using var reader = command.ExecuteReader();
        reader.Read();
        var total = (int)reader.GetInt64(0);
        var indexed = (int)reader.GetInt64(1);
        // Links are extracted in the same pass as symbols, so a fully parsed solution has reached L2.
        return new Completeness(total > 0 && indexed == total ? IndexLayer.L2 : IndexLayer.L0, indexed, total, 0);
    }

    private static void Execute(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        return (long)command.ExecuteScalar()!;
    }
}
