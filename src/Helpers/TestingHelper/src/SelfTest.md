# TestingHelper self test

Tools: `TestWatch`, `TestUnwatch`, `TestFailures`, `TestCoverage`, `TestAffected`, `RunTests`, `LiveTestStart`, `LiveTestStop`.

## Full self test

Fixture: a scratch solution with one passing and one failing xUnit test.

- `RunTests` (root = fixture): PASS when `passed` is false while the fixture's failing test exists, and `raw` holds the failing test's name. Then RunTests on a fixture with the failing test removed: PASS when `passed` is true.
- `LiveTestStart` (solutionPath = fixture): PASS when `ok` is true and `dotnet watch test` is running.
- `TestFailures`: PASS when the failing test appears within the watch timeout.
- `TestWatch` (solutionPath = fixture, ideHotReload = off): PASS when `ok` is true and `watching` is set.
- `TestUnwatch` (solutionPath = fixture): PASS when `ok` is true.
- `TestCoverage` (solutionPath = fixture, provider = Coverlet): PASS when `lineRate` is returned. `ok` is false while the fixture's failing test exists, and `error` holds the test output.
- `TestAffected` (root = fixture, changedFiles = one file in the library project): PASS when `ok` is true, and `projects` holds the library's test project and the test projects of projects that reference it, but not an unrelated test project.
- `TestAffected` (root = fixture, no changedFiles): PASS when `ok` is true and `changed` matches the files git reports as changed.
- `LiveTestStop` (solutionPath = fixture): PASS when `ok` is true and the watch process is gone.

Record each as PASS, FAIL or NOT RUN with the exact arguments and reply.
