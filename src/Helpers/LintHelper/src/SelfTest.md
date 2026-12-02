# LintHelper self test

Tools: `LintCheck`, `LintFix`.

## Full self test

Fixture: a scratch folder with a `.editorconfig` that lacks `root = true`, a `tsconfig.json` without `"strict": true`, and a `package.json` that lists `typescript` with no ESLint config.

- `LintCheck` (root = fixture folder, runDotnetFormat = false): PASS when `ok` is true, and `findings` names the missing `root = true`, the missing strict mode, and the missing ESLint config.
- `LintCheck` (root = a folder that does not exist): PASS when `ok` is false and `error` names the folder.
- `LintFix` (root = fixture folder with a clean project): PASS when `ok` is true and `clean` is true. On a fixture with a format violation, PASS when `clean` is false and `summary` lists the rule and a file:line.

Record each as PASS or FAIL with the exact arguments and reply.
