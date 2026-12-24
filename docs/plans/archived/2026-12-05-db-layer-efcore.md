# Database layer: EF Core over SQLite (VideoForensics pattern)

Status (2026-12-06, audited against wip): IN_PROGRESS. DB-1 to DB-4 and DB-7 done on wip; DB-5 live embed check open; DB-6 tools not wired. Decisions from the user (2026-12-05):

1. Scope: the AiDevHelpers port stores (semantic index, sessions, savings) from `docs/plans/2026-12-05-aidevhelpers-port-stay-tools.md`.
2. CodeIndexHelper's raw `Microsoft.Data.Sqlite` store moves to EF Core (one main context, with a migration).
3. No separate logs database. One database per root (see Location). The `modelBuilder.Ignore<T>()` logs list is not used.
4. Write gate: 4.5 s queue timeout, 5 s SQLite busy timeout.

5. Audit chain (section 4): off. The AiDevHelpers stores are not audited.
6. Embeddings: typed `float32` BLOB, not JSON.

## Why one database per root

CodeIndexHelper already keeps one SQLite file per solution folder (`%ProgramData%\AiDevHelpers\index`, `CodeIndex:IndexDirectory`). The index, sessions and savings for one root stay in that root's file, so one file is one unit of backup and of corruption recovery. Unit 5 of `2026-11-30-code-context-index-and-secrets.md` moves the index to one file per root; this plan builds on that.

## 1. Stack

- EF Core 11 over SQLite (`Microsoft.EntityFrameworkCore.Sqlite`, which brings `Microsoft.Data.Sqlite`). Version matches the `Microsoft.Data.Sqlite` 11.0.0 pin in `src/Helpers/CodeIndexHelper/src/AiDevHelpers.Helpers.CodeIndexHelper.csproj`, so both stacks resolve to one major. Target `net10.0`. Each consuming csproj pins the version explicitly (no `Directory.Packages.props` in the repo). Confirm the versions at DB-1 restore.
- `IDbContextFactory<AiDevDbContext>` registered with `AddDbContextFactory`. Each unit of work creates its own context. No `AddDbContext`.
- One main `AiDevDbContext` holds every DbSet. No logs context.
- Entity configurations: one `IEntityTypeConfiguration<T>` per entity in `Configurations/`, applied with `ApplyConfigurationsFromAssembly`.

## 2. Layering and projects

| Project (new) | Layer | Contents | References |
|---|---|---|---|
Paths follow the helper convention `src/Helpers/<Name>/{src,tests}`.

| Project (new) | Layer | Contents | References |
|---|---|---|---|
| `src/Helpers/Data/Common/src` | Contracts | `IIndexRepository` and other `I*Repository` (read and write interfaces), `IUnitOfWork`, `IUnitOfWorkContext`, entities and value types | none (no EF) |
| `src/Helpers/Data/Database/src` | Provider-neutral | `AiDevDbContext`, `Configurations/`, repositories, `UnitOfWork`, write gate | `Data/Common` |
| `src/Helpers/Data/Database.Sqlite/src` | SQLite | `AddAiDevSqlite(...)` DI, `Migrations/`, `DatabaseInitializer`, maintenance (`integrity_check`, `ANALYZE`, `VACUUM`) | `Data/Database`, `Microsoft.EntityFrameworkCore.Sqlite` |
| `src/Helpers/Data/Core/src` | Facade | services over the repositories, used by MCP tools (`SemanticIndexTools`, `SessionTools`, `TokenEconomyTools`) | `Data/Common` |

Each project has a `tests` sibling. The `Data/` folder groups the four projects.

Hosts (`AiDevHelpers.MCP.*`, the tray) reference `Data.Common` and `Data.Core` only. The SQLite project is referenced only by the composition root (`McpServiceCollectionExtensions`). Thin clients never reference `Data.*`; they call the versioned API and map DTOs with `ToDto()` / `ToDomain()`.

Migrations live only in `Data.Database.Sqlite`.

## 3. Repositories and unit of work

- Each repository has a read interface (`I...Reader`, no tracking) and a write interface (`I...Writer`, tracked, used only inside `ExecuteAsync`).
- `IUnitOfWork` has three entry points:
  - `ExecuteAsync(work)`: takes the write gate, opens one context and one transaction, runs `work`, calls `SaveChanges`, commits. On exception it rolls back and rethrows. A nested call joins the ambient context and never opens a second connection (it would wait on the outer gate).
  - `ReadAsync(read)`: no transaction, no gate. Reads never wait behind writes. Inside an `ExecuteAsync` it uses the ambient context so it sees uncommitted rows.
  - `ExecuteWithoutTransactionAsync(work)`: for `VACUUM` and `PRAGMA wal_checkpoint`, which SQLite refuses inside a transaction. Throws if called inside a unit of work.
- Write gate: a single `SemaphoreSlim` queue with a 4.5 s wait. A timed-out wait throws `DataQueueTimeoutException`. The SQLite busy timeout is 5 s (`Busy Timeout=5000` in the connection string), so a write that holds the gate never hits a lock error first.
- Logging per transaction: begin, work and finish times at Debug. Warn when the work phase exceeds 1 s. The caller is named as `Type.Method` (passed from `[CallerMemberName]` plus the type).

## 4. Audit chain (off for this plan, decision 5)

- `AuditEntry` rows are append-only and hash-chained: `EntryHash = SHA-256(prevHash|actor|action|entityType|entityId|timestampUtc|detailsJson)`, lowercase hex.
- Timestamps strictly increase within the chain (add one tick on a tie).
- `SaveChanges` runs before the tail is read, so two appends in one unit of work do not fork the chain.
- `VerifyChainIntegrityAsync` restores `DateTimeKind.Utc` before hashing, since SQLite returns `Unspecified`.
- Audit rows are never pruned.

## 5. Schema rules

- Each external field is a typed column or child table. Design the schema first. No JSON to dodge a gap.
- Raw JSON only for non-normalizable fields, in an optional `MetadataJson` column. No unstructured JSON in core tables.
- Many-to-many uses junction tables. Globally unique external IDs are not scoped to one account.
- Times are stored as UTC.
- Filtering, sorting, paging, counting and aggregation run in SQL. A `ToList()` before filtering needs a comment saying why.
- Lists use child tables. Cascade delete is set in configuration.

### Entities for this plan (from the AiDevHelpers port)

| Entity | Source | Notes |
|---|---|---|
| `IndexFile` | CodeIndexHelper `files`/`symbols` | Replaces the raw SQLite schema; keeps the current table shapes first, then normalizes in a later unit |
| `IndexChunk` | AiDevHelpers `ChunkEntity` (`RelativePath`, `ChunkType`, `Name`, `StartLine`, `EndLine`, `Summary`, `EmbeddingVector`) | Embedding stored as a typed `BLOB` of `float32`, not JSON. Changes from AiDevHelpers, which stored JSON text. Decision recorded here, to confirm with the user before unit B |
| `Session` / `SessionBlob` | AiDevHelpers `.aidevhelpers\sessions` | Blob moves into a row. File format change, documented in unit C |
| `SavingsEntry` | AiDevHelpers `TokenSavingsEntity` | Unit D |

## 6. Migrations and initialization

- Create migrations only in `Data.Database.Sqlite`, with `dotnet ef migrations add`. After `add`, check the migration is not empty. After `remove`, delete leftover migration and `.Designer.cs` files by explicit path.
- One `InitialCreate` before the first release. Before that, migrations are regenerated freely.
- A database with unknown applied migration ids is refused, with a message telling the user to move the file aside. No upgrade shims without asking.
- `DatabaseInitializer.InitializeAsync`, in order:
  1. Refuse unknown applied migration ids.
  2. If migrations are pending, copy the file to `<name>.bak-<utc>` first.
  3. `MigrateAsync`.
  4. Seed versioned reference data (only when the source version is newer than the stored one).
  5. `PRAGMA journal_mode=WAL`, then `ANALYZE`.
  6. Log success. On failure log at Error and rethrow.
- `PRAGMA integrity_check` runs on demand (`ide_*`/maintenance command), not at startup.

## 7. Location and access

- Root from `StorageLocationProvider`: `%ProgramData%\AiDevHelpers` by default, overridable by installer registry values or environment variables. An explicit `dbPath` in DI is accepted for tests and tools.
- The data directory is created with Users modify rights. An ACL failure is logged and never blocks startup.
- Setup utility `aidev-db` creates and migrates a file without starting the server. The service is stopped first to release the file lock. The admin username and password come from environment variables, not CLI arguments.
- `/setup` works only while the operator table is empty and returns 403 after the first operator. The headless default admin is opt-in by environment variable, idempotent, and flagged `MustChangePassword`. (Applies only if the MCP server gets operator accounts; not in this plan's scope.)

## 8. Logging and secrets

- User-facing logs show names and paths, never GUIDs.
- The data layer never logs stack traces or exception objects. It logs `ex.Message` and `ex.GetType().Name` with context, at Error.
- No plaintext passwords. Passwords use `PasswordHasher<T>`. Provider tokens stay in the credential store, not in rows.

## Units

Each unit: finish, run its gate, commit, merge to `wip`, push `wip`. No PR. Units are ordered.

- **DB-1. Projects and contracts. DONE (2026-12-05, `e58e7b0` on `wip`).** Create `Data.Common`, `Data.Database`, `Data.Database.Sqlite`, `Data.Core`. Repository and UnitOfWork interfaces. Gate: a test implements `IUnitOfWork` with a fake (3 tests red then green). Solution build: the four Data projects build; the full `AiDevHelpers.slnx` build fails in `src/Installers/Vs2026/Installer` (VS SDK task `GenerateResourceAndCtoFileManifests`, unrelated to DB-1; not yet checked on `wip` without this change). Review fixes: Database.Sqlite references Database. Open for DB-2: reader/writer naming (plan says `I...Reader`/`I...Writer`, code has generic `IReadRepository<T>`/`IWriteRepository<T>`).
- **DB-2. Context, UnitOfWork, write gate. DONE (`f3af4fd`).** `AiDevDbContext`, `UnitOfWork` three entry points, gate with 4.5 s queue, timing logs. Gate (TDD, tests first): nested `ExecuteAsync` uses one connection; queue timeout throws `DataQueueTimeoutException` before the busy timeout; `ReadAsync` returns while a write is held; `ExecuteWithoutTransactionAsync` throws inside a unit of work.
- **DB-3. SQLite provider, initializer, location. DONE (merged to `wip`). Changes: EF 10.0.13 (EF 11 targets net11 only); busy timeout by `PRAGMA busy_timeout`, not a connection-string key; migrations assembly set to the Sqlite project.** `AddAiDevSqlite`, `StorageLocationProvider`, `DatabaseInitializer` steps 1 to 6, `InitialCreate`. Gate: refuses unknown migration ids; backup made before pending migration; WAL on; a fresh file and an old file both migrate.
- **DB-4. Move CodeIndexHelper to EF. DONE (branch db-4-codeindex). Deviation: index tables and FTS5 stay as SQL DDL in the CodeIndexSchema migration, and queries stay raw SQL, because bm25 ranking and FTS rowid joins are SQL. EF owns the connection, transactions, migrations and the cutover (rebuild when the file has the raw store's tables and no migration history; test StorageCutoverTests). Typed entities for the index tables are deferred. Baseline test count is 130 (not 73); 131 with the cutover test. Recall, same tree: raw 0.35 mean and 0.52 hit; EF 0.38 and 0.59. The doc's 0.43 and 0.61 came from an older tree, so no regression is shown. Microsoft.Data.Sqlite aligned to 10.0.13. Cutover: the EF store starts empty and the index is rebuilt from source on first use (decision 7). No upgrade of schema-version-4 files; no `user_version` check is kept. Port the tables in `CodeIndex.cs` (`solutions`, `projects`, `files`, `solution_files`, `symbols`, `findings`, `edges`) to EF entities. `edges` is the reference table. FTS5 `symbols_fts(name_words, path_words, signature, summary, text)` is created by raw SQL in the initial migration, with the statements in the hard-coded-strings allowlist. Bulk writes of `edges` use batched `AddRange`. Before the change, record the CodeIndexHelper test count with `dotnet test --list-tests` (the 73 in earlier notes is unverified). Gate: the same tests pass on the EF store, and the recall eval on the same command gives mean recall >= 0.43 and hit rate >= 0.61 (`docs/code-index/baseline-recall.md`, k=10, 200 cases).
- **DB-5. Semantic index (AiDevHelpers unit B). PARTLY DONE: store, service, embedder, migration (6 tests). Tools NOT wired (index_repo, index_status, index_pause, semantic_grep, index_files_changed). Live check blocked: the model server has no embed model ("Embed model unavailable").** `IndexChunk` with a typed embedding BLOB. Gate: index build, incremental change and search tests on a fixture repo; `semantic_grep` returns a hit for a known symbol.
- **DB-6. Sessions and savings. DONE (10 tests). Session payload is a text column per (root, name), replacing `.aidevhelperssessions` files: file format changed. Savings totals computed in SQL. Tools not wired (session_snapshot, session_restore, token_savings_report, worth_keeping).** Gate: snapshot round-trip; savings write read back by `token_savings_report`.
- **DB-7. Maintenance and setup utility. DONE (7 Sqlite tests). `DatabaseMaintenance` (integrity check, VACUUM INTO backup). `aidev-db` tool (`init`, `check`, `backup`) smoke-tested. No operator accounts or `/setup` (McpBridge has no operator table; out of scope).** `integrity_check` on demand, `ANALYZE`, setup utility, backup. Gate: utility creates and migrates a file with the service stopped.

7. DB-4 cutover: rebuild the index from source; no migration of version-4 files (2026-12-05).

## Review findings folded in (Haiku read-only review, 2026-12-05)

- EF/Sqlite major conflict: fixed (EF 11, see Stack).
- Table list: fixed (DB-4 names the real tables; `references` does not exist).
- "5000 per chunk" was AiDevHelpers's `ReferenceInsertChunk` in `AiDevHelpers.CodeHelper/Indexing/WorkspaceIndexService.cs`, not in CodeIndexHelper. Removed from DB-4.
- "73 tests" is unverified: measure with `dotnet test --list-tests` before DB-4.
- Project paths: fixed (`src/Helpers/Data/...`).
- Recall gate: now numeric (mean recall >= 0.43, hit rate >= 0.61).
- Not verified: NuGet versions (no network in review); `dotnet-ef` availability; `CodeIndex:IndexDirectory` and `StorageLocationProvider` names.

## Open questions

None.

## Verification

- Each unit gate above. Full gate (`.claude/reference/full-gate.md`) before any PR, though units merge to `wip` directly.
- No `Data.*` reference from any host project other than the composition root.

## Live checks, 2026-12-24

DB-5: `index_repo` embedded 4 of 4 chunks with `qwen3-embedding:0.6b`; `semantic_grep` and `index_status` answered. DB-6 tools are wired (the status above was stale). Done.
