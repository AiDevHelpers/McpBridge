using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// The code index for one root: SQLite in WAL mode with FTS5 ranking. Layer 0 (solution, project and file
/// lists) is committed first so queries work at once; layer 1 (syntax symbols) fills in file by file,
/// one transaction per file, so a query never waits for the whole solution.
/// </summary>
public sealed class CodeIndex : IDisposable
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS solutions (id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE COLLATE NOCASE);
        CREATE TABLE IF NOT EXISTS projects (id INTEGER PRIMARY KEY, solution_id INTEGER NOT NULL REFERENCES solutions(id) ON DELETE CASCADE, path TEXT NOT NULL COLLATE NOCASE);
        CREATE TABLE IF NOT EXISTS files (id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE COLLATE NOCASE, hash TEXT, size INTEGER, indexed_utc TEXT);
        CREATE TABLE IF NOT EXISTS solution_files (solution_id INTEGER NOT NULL REFERENCES solutions(id) ON DELETE CASCADE, file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE, PRIMARY KEY (solution_id, file_id));
        CREATE TABLE IF NOT EXISTS symbols (id INTEGER PRIMARY KEY, file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE, key TEXT NOT NULL, key_exact INTEGER NOT NULL, name TEXT NOT NULL, kind TEXT NOT NULL, signature TEXT NOT NULL, line INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS symbols_file ON symbols(file_id);
        CREATE INDEX IF NOT EXISTS symbols_key ON symbols(key);
        CREATE VIRTUAL TABLE IF NOT EXISTS symbols_fts USING fts5(name_words, path_words, signature);
        """;

    private readonly SqliteConnection _connection;

    private CodeIndex(SqliteConnection connection) => _connection = connection;

    public static CodeIndex Open(string databasePath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        connection.Open();
        Execute(connection, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
        Execute(connection, Schema);
        return new CodeIndex(connection);
    }

    /// <summary>Registers the solution (layer 0), then parses files that are new or changed (layer 1). <paramref name="maxFiles"/> caps the files parsed in this run.</summary>
    public IndexRunResult IndexSolution(string solutionPath, int maxFiles = int.MaxValue)
    {
        var fullPath = Path.GetFullPath(solutionPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException(Strings.Format("SolutionNotFound", fullPath), fullPath);

        var solutionId = RegisterSolution(fullPath);

        int parsed = 0, skipped = 0;
        foreach (var (fileId, path, knownHash, indexed) in FilesOf(solutionId))
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                continue;
            }

            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (indexed && string.Equals(hash, knownHash, StringComparison.Ordinal))
            {
                skipped++;
                continue;
            }

            if (parsed >= maxFiles)
                break;

            StoreFile(fileId, path, hash, bytes.Length, System.Text.Encoding.UTF8.GetString(bytes));
            parsed++;
        }

        return new IndexRunResult(parsed, skipped);
    }

    public QueryResult Query(string solutionPath, string text, int limit)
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
            SELECT s.key, s.key_exact, s.name, s.kind, s.signature, f.path, s.line, -bm25(symbols_fts, 10.0, 2.0, 1.0) AS score
            FROM symbols_fts
            JOIN symbols s ON s.id = symbols_fts.rowid
            JOIN files f ON f.id = s.file_id
            WHERE symbols_fts MATCH $match
              AND s.file_id IN (SELECT file_id FROM solution_files WHERE solution_id = $solution)
            ORDER BY bm25(symbols_fts, 10.0, 2.0, 1.0), s.name, s.key
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$match", string.Join(" OR ", words.Select(w => $"\"{w}\"*")));
        command.Parameters.AddWithValue("$solution", solutionId.Value);
        command.Parameters.AddWithValue("$limit", limit);

        var hits = new List<SymbolHit>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            hits.Add(new SymbolHit(reader.GetString(0), reader.GetInt64(1) != 0, reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), (int)reader.GetInt64(6), reader.GetDouble(7)));

        return new QueryResult(hits, completeness);
    }

    public void Dispose() => _connection.Dispose();

    private long RegisterSolution(string solutionPath)
    {
        var projects = SolutionReader.ReadProjects(solutionPath);
        var sources = projects.Select(p => (Project: p, Files: SolutionReader.ReadSourceFiles(p))).ToList();

        using var transaction = _connection.BeginTransaction();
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

    private List<(long Id, string Path, string? Hash, bool Indexed)> FilesOf(long solutionId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT f.id, f.path, f.hash, f.indexed_utc IS NOT NULL FROM files f JOIN solution_files sf ON sf.file_id = f.id WHERE sf.solution_id = $s ORDER BY f.path";
        command.Parameters.AddWithValue("$s", solutionId);
        var rows = new List<(long, string, string?, bool)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt64(3) != 0));

        return rows;
    }

    private void StoreFile(long fileId, string path, string hash, int size, string source)
    {
        var symbols = SyntaxSymbolExtractor.Extract(source);
        var pathWords = NameTokenizer.Join(string.Join(' ', path.Split('\\', '/').TakeLast(3)));

        using var transaction = _connection.BeginTransaction();
        Execute(_connection, "DELETE FROM symbols_fts WHERE rowid IN (SELECT id FROM symbols WHERE file_id = $f)", ("$f", fileId));
        Execute(_connection, "DELETE FROM symbols WHERE file_id = $f", ("$f", fileId));
        foreach (var symbol in symbols)
        {
            Execute(
                _connection,
                "INSERT INTO symbols(file_id, key, key_exact, name, kind, signature, line) VALUES ($f, $k, $e, $n, $kind, $sig, $line)",
                ("$f", fileId), ("$k", symbol.Key), ("$e", symbol.KeyExact ? 1 : 0), ("$n", symbol.Name), ("$kind", symbol.Kind), ("$sig", symbol.Signature), ("$line", symbol.Line));
            Execute(
                _connection,
                "INSERT INTO symbols_fts(rowid, name_words, path_words, signature) VALUES (last_insert_rowid(), $nw, $pw, $sig)",
                ("$nw", NameTokenizer.Join(symbol.Name)), ("$pw", pathWords), ("$sig", NameTokenizer.Join(symbol.Signature)));
        }

        Execute(_connection, "UPDATE files SET hash = $h, size = $z, indexed_utc = $t WHERE id = $f", ("$h", hash), ("$z", size), ("$t", DateTime.UtcNow.ToString("O")), ("$f", fileId));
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
        return new Completeness(total > 0 && indexed == total ? IndexLayer.L1 : IndexLayer.L0, indexed, total, 0);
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
