using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiDevHelpers.Data.Database.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class CodeIndexSchema : Migration
    {
        /// <summary>
        ///     The code index tables and their FTS5 table. The statements are SQL because the ranking
        ///     (bm25) and the FTS rowid joins are SQL; they run through the EF connection.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS solutions (id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE COLLATE NOCASE);
                CREATE TABLE IF NOT EXISTS projects (id INTEGER PRIMARY KEY, solution_id INTEGER NOT NULL REFERENCES solutions(id) ON DELETE CASCADE, path TEXT NOT NULL COLLATE NOCASE);
                CREATE TABLE IF NOT EXISTS files (id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE COLLATE NOCASE, hash TEXT, size INTEGER, mtime_ticks INTEGER, indexed_utc TEXT);
                CREATE TABLE IF NOT EXISTS solution_files (solution_id INTEGER NOT NULL REFERENCES solutions(id) ON DELETE CASCADE, file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE, PRIMARY KEY (solution_id, file_id));
                CREATE TABLE IF NOT EXISTS symbols (id INTEGER PRIMARY KEY, file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE, key TEXT NOT NULL, key_exact INTEGER NOT NULL, name TEXT NOT NULL, kind TEXT NOT NULL, signature TEXT NOT NULL, summary TEXT, line INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS symbols_file ON symbols(file_id);
                CREATE INDEX IF NOT EXISTS symbols_key ON symbols(key);
                CREATE TABLE IF NOT EXISTS findings (id INTEGER PRIMARY KEY, file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE, line INTEGER NOT NULL, rule_id TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS findings_file ON findings(file_id);
                CREATE TABLE IF NOT EXISTS edges (id INTEGER PRIMARY KEY, file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE, kind TEXT NOT NULL, from_key TEXT, from_name TEXT NOT NULL, to_name TEXT NOT NULL COLLATE NOCASE, line INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS edges_file ON edges(file_id);
                CREATE INDEX IF NOT EXISTS edges_from ON edges(from_key);
                CREATE INDEX IF NOT EXISTS edges_to ON edges(to_name);
                CREATE VIRTUAL TABLE IF NOT EXISTS symbols_fts USING fts5(name_words, path_words, signature, summary, text);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS symbols_fts;
                DROP TABLE IF EXISTS edges;
                DROP TABLE IF EXISTS findings;
                DROP TABLE IF EXISTS symbols;
                DROP TABLE IF EXISTS solution_files;
                DROP TABLE IF EXISTS files;
                DROP TABLE IF EXISTS projects;
                DROP TABLE IF EXISTS solutions;
                """);
        }
    }
}
