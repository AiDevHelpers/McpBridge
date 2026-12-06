# Database layer: EF Core over SQLite (VideoForensics pattern)

Status: PLAN (2026-12-05). Not started. Decisions from the user (2026-12-05):

1. Scope: the TokenSaver port stores (semantic index, sessions, savings) from `docs/plans/2026-12-05-tokensaver-port-stay-tools.md`.
2. CodeIndexHelper's raw `Microsoft.Data.Sqlite` store moves to EF Core (one main context, with a migration).
3. No separate logs database. One database per root (see Location). The `modelBuilder.Ignore<T>()` logs list is not used.
4. Write gate: 4.5 s queue timeout, 5 s SQLite busy timeout.

Open item: audit chain (section 4) applies only if the user says the TokenSaver data needs an audit trail. Not decided; default is off.

## Why one database per root

CodeIndexHelper already keeps one SQLite file per solution folder (`%ProgramData%\AiDevHelpers\index`, `CodeIndex:IndexDirectory`). The index, sessions and savings for one root stay in that root's file, so one file is one unit of backup and of corruption recovery. Unit 5 of `2026-11-30-code-context-index-and-secrets.md` moves the index to one file per root; this plan builds on that.

## 1. Stack

- EF Core 10 over SQLite (`Microsoft.EntityFrameworkCore.Sqlite`, which brings `Microsoft.Data.Sqlite`).
- `IDbContextFactory<AiDevDbContext>` registered with `AddDbContextFactory`. Each unit of work creates its own context. No `AddDbContext`.
- One main `AiDevDbContext` holds every DbSet. No logs context.
- Entity configurations: one `IEntityTypeConfiguration<T>` per entity in `Configurations/`, applied with `ApplyConfigurationsFromAssembly`.
- Versions to confirm at build time with `dependency-selection` (the pattern assumes EF 10; check the current release against `net10.0`).

## 2. Layering and projects

| Project (new) | Layer | Contents | References |
|---|---|---|---|
| `src/Helpers/Data.Common` | Contracts | `IIndexRepository` and other `I*Repository` (read and write interfaces), `IUnitOfWork`, `IUnitOfWorkContext`, entities and value types | none (no EF) |
| `src/Helpers/Data.Database` | Provider-neutral | `AiDevDbContext`, `Configurations/`, repositories, `UnitOfWork`, write gate | `Data.Common` |
| `src/Helpers/Data.Database.Sqlite` | SQLite | `AddAiDevSqlite(...)` DI, `Migrations/`, `DatabaseInitializer`, maintenance (`integrity_check`, `ANALYZE`, `VACUUM`) | `Data.Database`, `Microsoft.EntityFrameworkCore.Sqlite` |
| `src/Helpers/Data.Core` | Facade | services over the repositories, used by MCP tools (`SemanticIndexTools`, `SessionTools`, `TokenEconomyTools`) | `Data.Common` |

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

## 4. Audit chain (only if the user confirms, see open item)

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

### Entities for this plan (from the TokenSaver port)

| Entity | Source | Notes |
|---|---|---|
| `IndexFile` | CodeIndexHelper `files`/`symbols` | Replaces the raw SQLite schema; keeps the current table shapes first, then normalizes in a later unit |
| `IndexChunk` | TokenSaver `ChunkEntity` (`RelativePath`, `ChunkType`, `Name`, `StartLine`, `EndLine`, `Summary`, `EmbeddingVector`) | Embedding stored as a typed `BLOB` of `float32`, not JSON. Changes from TokenSaver, which stored JSON text. Decision recorded here, to confirm with the user before unit B |
| `Session` / `SessionBlob` | TokenSaver `.tokensaver\sessions` | Blob moves into a row. File format change, documented in unit C |
| `SavingsEntry` | TokenSaver `TokenSavingsEntity` | Unit D |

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

- **DB-1. Projects and contracts.** Create `Data.Common`, `Data.Database`, `Data.Database.Sqlite`, `Data.Core`. Repository and UnitOfWork interfaces. Gate: solution builds; a test implements `IUnitOfWork` with a fake.
- **DB-2. Context, UnitOfWork, write gate.** `AiDevDbContext`, `UnitOfWork` three entry points, gate with 4.5 s queue, timing logs. Gate (TDD, tests first): nested `ExecuteAsync` uses one connection; queue timeout throws `DataQueueTimeoutException` before the busy timeout; `ReadAsync` returns while a write is held; `ExecuteWithoutTransactionAsync` throws inside a unit of work.
- **DB-3. SQLite provider, initializer, location.** `AddAiDevSqlite`, `StorageLocationProvider`, `DatabaseInitializer` steps 1 to 6, `InitialCreate`. Gate: refuses unknown migration ids; backup made before pending migration; WAL on; a fresh file and an old file both migrate.
- **DB-4. Move CodeIndexHelper to EF.** Port `CodeIndex` storage (`files`, `symbols`, `references`, FTS5) to EF entities. FTS5 is created by raw SQL in the initial migration, with the statements in the hard-coded-strings allowlist. Bulk insert of references (5000 per chunk today) uses `ExecuteUpdate`/batched `AddRange`. Gate: the existing CodeIndexHelper tests (73 green) pass unchanged on the EF store, and the recall baseline (`docs/code-index/baseline-recall.md`) does not drop.
- **DB-5. Semantic index (TokenSaver unit B).** `IndexChunk` with a typed embedding BLOB. Gate: index build, incremental change and search tests on a fixture repo; `semantic_grep` returns a hit for a known symbol.
- **DB-6. Sessions and savings (TokenSaver units C, D).** Gate: snapshot round-trip; savings write read back by `token_savings_report`.
- **DB-7. Maintenance and setup utility.** `integrity_check` on demand, `ANALYZE`, setup utility, backup. Gate: utility creates and migrates a file with the service stopped.

## Open questions (asked one at a time before DB-1)

1. Audit chain on the TokenSaver data (section 4): on or off? Default off.
2. Embedding storage: typed BLOB of `float32` (recommended) or keep TokenSaver's JSON text for compatibility with its existing rows? (No existing rows to keep: the TokenSaver store is archived, so the recommendation is BLOB.)
3. Timeouts: 4.5 s queue and 5 s busy, from the user's answer. Confirm the 5 s busy timeout is also the connection-string value.

## Verification

- Each unit gate above. Full gate (`.claude/reference/full-gate.md`) before any PR, though units merge to `wip` directly.
- No `Data.*` reference from any host project other than the composition root.
