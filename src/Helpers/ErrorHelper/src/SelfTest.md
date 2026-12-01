# ErrorHelper self test

Tools: `ErrorIngest`, `ErrorList`, `ErrorSnapshot`, `ErrorChanges`, `BuildWatch`.

## Full self test

Fixture: build output text with one error (`CS1002`) and one warning (`CA1822`).

- `ErrorIngest` (output = the fixture text, solutionPath = fixture): PASS when `ok` is true.
- `ErrorList` (kind = errors): PASS when `ok` is true and `items` contains `CS1002`.
- `ErrorList` (kind = warnings, codes = CA1822): PASS when `count` is 1.
- `ErrorList` (kind = unknown): PASS when `ok` is false.
- `ErrorSnapshot`: PASS when `ok` is true and `snapshotId` is returned.
- `ErrorIngest` (output = the fixture text plus one new warning), then `ErrorChanges` (snapshotId from ErrorSnapshot): PASS when `items` holds only the new warning. `ErrorChanges` lists additions, not removals.

- `BuildWatch` (logPath = a temp file with two lines, sinceLine = 1): PASS when `ok` is true and `new_lines` is the second line.

Record each as PASS or FAIL with the exact arguments and reply.
