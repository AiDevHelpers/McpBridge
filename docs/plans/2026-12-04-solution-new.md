# solution_new: dotnet, Visual Studio and VS Code backends

Status: unit 1 done on `feat/solution-new`. Units 2 to 5 await approval.

## Goal

`solution_new_plan` / `solution_new_confirm` create a solution (`.sln` or `.slnx`, or a template from `project_types_list` with `type` solution). The backend follows the user's preferred IDE: Visual Studio through the bridge, VS Code through the bridge, or the .NET SDK (`dotnet new`) when no IDE is preferred or open. Creation goes through each IDE's own API, not hand-written files.

## Units

1. **dotnet backend (done).** `SolutionCreator` in ProjectHelper, tools `solution_new_plan` / `solution_new_confirm`, `type` option on `project_types_list`, tests in `SolutionNewTests`.
2. **Backend seam.** `ISolutionBackend` (plan check stays in `SolutionCreator`; create and rollback move behind the seam). The dotnet backend is the first implementation. Tests drive the seam with a fake.
3. **Visual Studio backend.** New bridge action `ide_new_solution` in `IdeActions.cs`: `DTE.Solution.Create` then `SaveAs` for `.sln`; `.slnx` through the `IVsSolution` save path the running VS supports. Template solutions go through `Solution2.AddFromTemplate`. Check both VS 18 instances (Community, Insiders).
4. **VS Code backend.** The matching action in `ideActions.ts` / `projectShell.ts`, so VS Code behaves the same (VS Code has no solution API: it runs the C# Dev Kit solution command when present, else `dotnet new`).
5. **Preference routing.** `SolutionNewConfirm` reads the preferred IDE (`PreferredIdeTools`, `ide_get_preferred`): VS preferred and an instance open, use the VS backend; VS Code preferred, use that; otherwise dotnet. The plan reports which backend it will use.

## Open points for the user

- Which VS API creates `.slnx` (the DTE `SaveAs` extension may only write `.sln` in the installed VS 18 build): to be confirmed in unit 3 by trying it in a live VS; if only `.sln` is possible, the VS backend creates `.slnx` by `dotnet new sln --format slnx` and opens it.
- Whether the VS Code backend should depend on the C# Dev Kit.
