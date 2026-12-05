# CodeIndexHelper self test

Tools: `CodeContext`, `GetSymbol`, `CodeChanges`, `CodeRefresh`.

The index lives under `%ProgramData%\AiDevHelpers\index` (or the `CodeIndex:IndexDirectory` setting). Every reply carries `completeness`: the layer reached and the files indexed out of the total.

## Full self test

Fixture: a folder with a `.sln`, one `.csproj`, and two `.cs` files. One file declares `class RingAuthenticator` with a method `Validate`; the other declares `class Invoice`.

- `CodeContext` (solution = fixture `.sln`, query = `fix the ring auth`): PASS when `ok` is true, `entries` lists `RingAuthenticator` first with a `why` that starts with `seed`, and lists `Validate` with a `why` that names `RingAuthenticator`.
- `CodeContext` (same query, budget = 60): PASS when `usedTokens` is at most 60 and `truncated` is true.
- `CodeContext` (query = empty): PASS when `ok` is false and `error` says the query is empty.
- `CodeContext` (solution = a relative path): PASS when `ok` is false and `error` says the full path is needed.
- `CodeContext` (add `interface IRingStore`, `class RingStore : IRingStore`, a file with `services.AddScoped<IRingStore, RingStore>();` and a `RingStoreTests` class with a `[Fact]`; query = `IRingStore`): PASS when `completeness.layer` is `L2`, `RingStore` is listed with a `why` that names DI and `IRingStore`, and a query of `RingStore` lists `RingStoreTests` with a `why` that starts with `tests`.
- `GetSymbol` (id = the `key` of `RingAuthenticator` from the first call): PASS when `ok` is true and `members` includes `Validate`.
- `GetSymbol` (id = `T:Nope.Missing`): PASS when `ok` is false and `error` says the symbol is not in the index.
- `CodeChanges` (fixture inside a git repo with a `base` branch, then a new branch that edits `RingAuthenticator.cs` and adds a file): PASS when `ok` is true, `baseRef` is `base`, `files` lists both files (`M` and `A`), and `symbols` lists the added type.
- `CodeChanges` (fixture not in a git repo): PASS when `ok` is true, `files` is empty and `note` says there is no change set.
- `CodeRefresh` (fixture inside a git repo with a `base` branch, then a new branch; edit a file on disk after the first `CodeContext`): PASS when `ok` is true, `changedFiles` is at least 1 and `CodeContext` then finds the edit.
- `CodeRefresh` (fixture not in a git repo): PASS when `ok` is true, `refreshed` is 0 and `note` says there is no change set.
- Secret check: add `private const string Password = "Sup3rS3cretValue9";` to the fixture and repeat the first call. PASS when the value appears nowhere in any reply.

Record each as PASS, FAIL or NOT RUN with the exact arguments and reply.
