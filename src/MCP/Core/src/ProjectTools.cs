using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.ProjectHelper;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Project templates, project audit, and the add and fix tools for .NET projects. Writes are two-step and need approval.</summary>
[ToolCategory("other")]
[McpServerToolType]
internal sealed class ProjectTools(
    IIdeBridge bridge,
    ISolutionIdeStarter? starter = null,
    Func<AiDevHelpers.IdeHelpers.Core.VsInstance, bool>? bridgeAnswers = null,
    TimeSpan? readyTimeout = null)
{
    private ISolutionIdeStarter Starter => starter ?? new SolutionIdeStarter();

    // Backend per solution_new token, set at plan time and used once at confirm: the backend name and, for vs, the instance pid.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Backend, int? Pid)> PendingBackends = new();

    // A verified custom backend chosen at plan time, used once at confirm.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AiDevHelpers.IdeHelpers.Core.CustomBackendEntry> PendingCustom = new();

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("List the .NET templates the SDK offers (dotnet new list --type project, or solution for multi-project solution templates such as maui-multiproject). Optional language (C#, F#, VB) and tag filters.")]
    public static async Task<string> ProjectTypesList(
        [Description("Optional language: C#, F# or VB")] string? language = null,
        [Description("Optional tag, matched inside the tag cell, e.g. Test Project")] string? tag = null,
        [Description("Template type: project (default) or solution")] string type = "project",
        CancellationToken ct = default)
    {
        if (!string.Equals(type, "project", StringComparison.OrdinalIgnoreCase) && !string.Equals(type, "solution", StringComparison.OrdinalIgnoreCase))
        {
            return Json(new { ok = false, error = Strings.Get("ProjectTypeInvalid") });
        }

        var request = new CommandRequest
        {
            FileName = "dotnet",
            Arguments = ["new", "list", "--type", type.ToLowerInvariant()],
            Timeout = TimeSpan.FromMinutes(2),
        };

        var run = await CommandSeam.Default(request, ct);
        if (!run.Launched || run.ExitCode != 0)
        {
            return Json(new { ok = false, error = run.LaunchError ?? (string.IsNullOrWhiteSpace(run.StdErr) ? run.StdOut : run.StdErr).Trim() });
        }

        var parsed = TemplateList.Parse(run.StdOut);
        if (!parsed.Ok)
        {
            return Json(new { ok = false, error = parsed.Error });
        }

        var filtered = TemplateList.Filter(parsed.Items, language, tag);
        if (!string.Equals(type, "project", StringComparison.OrdinalIgnoreCase))
        {
            return Json(new { ok = true, count = filtered.Count, items = filtered.Select(t => new { t.Name, t.ShortName, t.Languages, t.Tags }) });
        }

        var workloads = await CommandSeam.Default(new CommandRequest { FileName = "dotnet", Arguments = ["workload", "list"], Timeout = TimeSpan.FromMinutes(2) }, ct);
        var installedParsed = workloads.Success ? DotnetWorkloadParser.ParseInstalled(workloads.StdOut) : null;
        var installed = installedParsed is { Ok: true } ? installedParsed.Items.Select(w => w.Id).ToList() : null;
        var unlistedAllowed = language is null && tag is null;
        var entries = TemplateAvailability.Evaluate(parsed.Items, installed)
            .Where(e => e.Info is null ? unlistedAllowed : filtered.Any(f => f.ShortName == e.ShortName))
            .ToList();
        return Json(new
        {
            ok = true,
            workloadsKnown = installed is not null,
            count = entries.Count,
            items = entries.Select(e => new
            {
                Name = e.Info?.Name ?? e.ShortName,
                e.ShortName,
                Languages = e.Info?.Languages ?? Array.Empty<string>(),
                Tags = e.Info?.Tags ?? Array.Empty<string>(),
                Source = e.Source.ToString(),
                Available = e.Available,
                e.RequiredWorkloads,
                e.MissingWorkloads,
            }),
        });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Audit the repo's .NET projects against .aidevhelpers/project-standards.json: framework (with exceptions), required properties, required analyzers, test SDK, and package versions pinned differently. Read only. ok is false when any error is found.")]
    public static string ProjectAudit(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Optional repo-relative project path to audit one project")] string? project = null)
    {
        var standards = ProjectStandardsFile.Read(root);
        var report = AiDevHelpers.Helpers.ProjectHelper.ProjectAudit.Run(root, standards.Standards, project);
        return Json(new
        {
            ok = report.Ok,
            warnings = standards.Warnings,
            findings = report.Findings.Select(f => new { f.Project, f.Severity, f.Check, f.Message }),
        });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan the edits that bring projects to .aidevhelpers/project-standards.json: set properties, add missing analyzers and the test SDK, align differing package versions, retarget refused frameworks. Writes nothing; returns the actions and a token for project_fix_confirm. skip lists action ids to leave out (Kind:project:name).")]
    public static string ProjectFixPlan(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Optional repo-relative project path to plan for one project")] string? project = null,
        [Description("Action ids to leave out, e.g. SetProperty:src/A/A.csproj:Nullable")] string[]? skip = null)
    {
        var plan = AiDevHelpers.Helpers.ProjectHelper.ProjectFixer.Plan(root, project, skip ?? []);
        return Json(new
        {
            ok = true,
            token = plan.Token,
            actions = plan.Actions.Select(a => new { a.Id, a.Project, kind = a.Kind.ToString(), a.Name, a.Value, a.Description }),
            notes = plan.Notes,
        });
    }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Apply a plan from project_fix_plan. Re-checks the plan, applies the edits, re-audits, and builds each changed project with -warnaserror. Any failure restores every file to its original bytes. Tokens are single use and expire after 15 minutes.")]
    public static async Task<string> ProjectFixConfirm(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Token returned by project_fix_plan")] string token,
        CancellationToken ct = default)
    {
        var result = await AiDevHelpers.Helpers.ProjectHelper.ProjectFixer.ConfirmAsync(root, token, CommandSeam.Default, ct);
        return Json(new { ok = result.Ok, error = result.Error, changed = result.Changed, buildOutput = result.BuildOutput });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan adding a .NET project from a dotnet new template to a .slnx solution, set up to the standards (properties, analyzers, test SDK for *.Tests). Framework defaults to the standard and is refused when another framework has no exception. folder is optional when the solution's layout gives a default. Writes nothing; returns a token for project_add_confirm.")]
    public static async Task<string> ProjectAddPlan(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Solution file, repo-relative, e.g. AiDevHelpers.slnx")] string solution,
        [Description("Template short name from project_types_list, e.g. classlib")] string template,
        [Description("Project name, e.g. Foo.Bar")] string name,
        [Description("Repo-relative project folder; optional when the layout gives a default")] string? folder = null,
        [Description("Solution folder, e.g. /Helpers/Foo/; omit to add at the top level")] string? solutionFolder = null,
        [Description("Language: C#, F# or VB")] string language = "C#",
        [Description("Target framework; defaults to the standard base framework")] string? framework = null,
        [Description("Extra package ids to add at the repo's pinned version")] string[]? packages = null,
        CancellationToken ct = default)
    {
        var request = new AiDevHelpers.Helpers.ProjectHelper.AddRequest(root, solution, template, name, folder, solutionFolder, language, framework, packages ?? []);
        var plan = await AiDevHelpers.Helpers.ProjectHelper.ProjectAdder.PlanAsync(request, CommandSeam.Default, ct);
        string? workloadError = null;
        string? workloadCommand = null;
        if (plan.MissingWorkloads is { Count: > 0 } missing)
        {
            if (missing.Count > 1)
            {
                workloadError = Strings.Format("AddMultipleWorkloads", string.Join(", ", missing));
            }
            else
            {
                var install = Installs.Plan(missing[0], []);
                workloadError = install.Ok ? null : install.Error;
                workloadCommand = install.Plan?.Command;
                plan = plan with { WorkloadToken = install.Plan?.Token };
            }
        }

        return Json(new
        {
            ok = plan.Errors.Count == 0 && !plan.NeedsUserChoice && workloadError is null,
            token = plan.Token,
            projectPath = plan.ProjectPath,
            framework = plan.Framework,
            errors = plan.Errors,
            notes = plan.Notes,
            edits = plan.Edits.Select(a => new { a.Id, a.Description }),
            stubs = plan.Stubs,
            templateName = plan.TemplateName,
            needsUserChoice = plan.NeedsUserChoice,
            missingWorkloads = plan.MissingWorkloads ?? [],
            workloadToken = plan.WorkloadToken,
            workloadCommand,
            workloadNote = workloadCommand is null ? null : Strings.Get("WorkloadNeedsAdmin"),
            workloadError,
        });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Apply a plan from project_add_plan: creates the project with dotnet new, removes template stubs, applies the edits, lists the project in the solution, and builds it with -warnaserror. A failed build removes what was created and restores the solution. When project_add_plan returned a missing workload, pass its workloadToken from workload_install_plan: the workload install runs first (elevated) and nothing else runs if it fails. Tokens are single use and expire after 15 minutes.")]
    public static async Task<string> ProjectAddConfirm(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Token returned by project_add_plan")] string token,
        [Description("Workload token from workload_install_plan; required when project_add_plan reported a missing workload")] string? workloadToken = null,
        CancellationToken ct = default)
    {
        var workloadInstalled = false;
        if (workloadToken is not null)
        {
            var install = await Installs.ConfirmAsync(workloadToken, ct);
            if (!install.Ok)
            {
                return Json(new { ok = false, error = install.Error, changed = Array.Empty<string>(), buildOutput = (string?)null, workloadInstalled = false });
            }

            workloadInstalled = true;
        }

        var result = await AiDevHelpers.Helpers.ProjectHelper.ProjectAdder.ConfirmAsync(root, token, CommandSeam.Default, ct);
        var error = result.Ok || !workloadInstalled || result.Error is null
            ? result.Error
            : result.Error + " " + Strings.Get("AddWorkloadStays");
        return Json(new { ok = result.Ok, error, changed = result.Changed, buildOutput = result.BuildOutput, workloadInstalled });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan a new solution with dotnet new. template is sln (a bare solution file, the default) or a short name from project_types_list with type solution. format (slnx default, or sln) applies to the sln template. folder is repo-relative: the repo root by default for sln, the solution name for other templates. Refuses an existing file, a non-empty template folder and a folder outside the repo. Writes nothing; returns a token for solution_new_confirm. Projects can be added to an .slnx afterwards with project_add_plan; an .sln is not supported there.")]
    public async Task<string> SolutionNewPlan(
        [Description("Repo root the solution is created in")] string root,
        [Description("Solution name, e.g. Foo.Bar")] string name,
        [Description("Repo-relative folder; see the tool description for the default")] string? folder = null,
        [Description("sln (default) or a short name from project_types_list type solution")] string template = "sln",
        [Description("slnx (default) or sln; only for the sln template")] string format = "slnx",
        [Description("auto (default: the repo, then the global preferredIde, else dotnet), dotnet, vs or vscode. vs and vscode need the sln template; an IDE that is not running is launched at confirm.")] string backend = "auto",
        CancellationToken ct = default)
    {
        var repoPreferred = AiDevHelpers.IdeHelpers.Core.PreferredIdeFile.Read(Path.Combine(root, ".claude", "aidevhelpers.json"));
        var globalPreferred = AiDevHelpers.IdeHelpers.Core.PreferredIdeFile.Read(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "aidevhelpers.json"));
        var globalSettings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "aidevhelpers.json");
        var registry = AiDevHelpers.IdeHelpers.Core.CustomBackendRegistry.Parse(File.Exists(globalSettings) ? File.ReadAllText(globalSettings) : "{}");
        var customEntry = registry.Entries.FirstOrDefault(e => string.Equals(e.Name, backend.Trim(), StringComparison.OrdinalIgnoreCase));
        var choice = AiDevHelpers.IdeHelpers.Core.BackendSelection.Choose(backend, repoPreferred, globalPreferred, registry.Entries.Select(e => e.Name).ToList());
        if (choice.Backend is not null && customEntry is not null && string.Equals(choice.Backend, customEntry.Name, StringComparison.OrdinalIgnoreCase))
        {
            var pinned = AiDevHelpers.IdeHelpers.Core.CustomBackendVerifier.Verify(customEntry.Command, customEntry.Sha256);
            if (!pinned.Ok)
            {
                return Json(new { ok = false, token = (string?)null, solutionPath = (string?)null, folder = (string?)null, errors = new[] { pinned.Error }, notes = Array.Empty<string>(), backend = (string?)null });
            }
        }
        if (choice.Error is not null)
        {
            return Json(new { ok = false, token = (string?)null, solutionPath = (string?)null, folder = (string?)null, errors = new[] { choice.Error }, notes = Array.Empty<string>(), backend = (string?)null });
        }

        int? vsPid = null;
        string? launchNote = null;
        if (choice.Backend == "vs")
        {
            if (!string.Equals(template, "sln", StringComparison.OrdinalIgnoreCase))
            {
                return Json(new { ok = false, token = (string?)null, solutionPath = (string?)null, folder = (string?)null, errors = new[] { Strings.Get("VsBackendSlnOnly") }, notes = Array.Empty<string>(), backend = (string?)null });
            }

            vsPid = bridge.ListRunning().FirstOrDefault(i => string.IsNullOrWhiteSpace(i.SolutionPath))?.Pid;
            launchNote = vsPid is null ? Strings.Get("VsWillBeLaunched") : null;
        }

        if (choice.Backend == "vscode")
        {
            if (!string.Equals(template, "sln", StringComparison.OrdinalIgnoreCase))
            {
                return Json(new { ok = false, token = (string?)null, solutionPath = (string?)null, folder = (string?)null, errors = new[] { Strings.Get("VsCodeBackendSlnOnly") }, notes = Array.Empty<string>(), backend = (string?)null });
            }

            var pick = AiDevHelpers.IdeHelpers.Core.VsCodeTarget.Pick(bridge.ListRunning());
            vsPid = pick.Pid;
            launchNote = pick.Pid is null ? Strings.Get("VsCodeWillBeLaunched") : null;
        }

        var plan = await SolutionCreator.PlanAsync(new SolutionRequest(root, name, folder, template, format), CommandSeam.Default, ct);
        if (plan.Token is not null)
        {
            PendingBackends[plan.Token] = (choice.Backend ?? "dotnet", vsPid);
            if (customEntry is not null && string.Equals(choice.Backend, customEntry.Name, StringComparison.OrdinalIgnoreCase))
            {
                PendingCustom[plan.Token] = customEntry;
            }
        }

        var notes = plan.Notes.Concat(new[] { choice.Note, launchNote }.OfType<string>()).ToList();
        return Json(new { ok = plan.Errors.Count == 0, token = plan.Token, solutionPath = plan.SolutionPath, folder = plan.Folder, errors = plan.Errors, notes, backend = choice.Backend });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Apply a plan from solution_new_plan: runs dotnet new sln --format slnx. A failure removes any folder it created. Tokens are single use and expire after 15 minutes. Add projects afterwards with project_add_plan.")]
    public async Task<string> SolutionNewConfirm(
        [Description("Repo root the plan was made for")] string root,
        [Description("Token returned by solution_new_plan")] string token,
        CancellationToken ct = default)
    {
        var (backendName, vsPid) = PendingBackends.TryRemove(token, out var pending) ? pending : ("dotnet", (int?)null);
        var customForConfirm = PendingCustom.TryRemove(token, out var customEntry) ? customEntry : null;
        ISolutionBackend backend = customForConfirm is not null ? new CustomSolutionBackend(customForConfirm) : backendName switch
        {
            "vs" when vsPid is int vsId => new VsSolutionBackend(bridge, vsId),
            "vs" => new LaunchingVsSolutionBackend(
                bridge, Starter, bridgeAnswers ?? Tools.IdeSolutionOpener.PipeAnswers, readyTimeout ?? TimeSpan.FromMinutes(3)),
            "vscode" when vsPid is int codeId => new VsCodeSolutionBackend(bridge, codeId, new DotnetSolutionBackend(CommandSeam.Default)),
            "vscode" => new LaunchingVsCodeSolutionBackend(Starter, new DotnetSolutionBackend(CommandSeam.Default)),
            _ => new DotnetSolutionBackend(CommandSeam.Default),
        };
        var result = await SolutionCreator.ConfirmAsync(root, token, CommandSeam.Default, backend, ct);
        return Json(new { ok = result.Ok, error = result.Error, changed = result.Changed });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan a test project beside a source project: <Source>.Tests, referencing the source, with the repo's test runner packages, the test SDK and the standards. folder defaults to the solution's test layout. seedTest adds one failing test. Writes nothing; returns a token for project_add_test_confirm.")]
    public static async Task<string> ProjectAddTestPlan(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Solution file, repo-relative, e.g. AiDevHelpers.slnx")] string solution,
        [Description("Source project path, repo-relative, e.g. src/Core/Core.csproj")] string sourceProject,
        [Description("Repo-relative test folder; optional when the layout gives a default")] string? folder = null,
        [Description("Solution folder, e.g. /Core/; omit to add at the top level")] string? solutionFolder = null,
        [Description("Add one failing test so the project starts red")] bool seedTest = false,
        CancellationToken ct = default)
    {
        var plan = await AiDevHelpers.Helpers.ProjectHelper.TestProjectAdder.PlanAsync(root, solution, sourceProject, folder, solutionFolder, seedTest, CommandSeam.Default, ct);
        return Json(new
        {
            ok = plan.Errors.Count == 0,
            token = plan.Token,
            projectPath = plan.ProjectPath,
            framework = plan.Framework,
            errors = plan.Errors,
            notes = plan.Notes,
            edits = plan.Edits.Select(a => new { a.Id, a.Description }),
            stubs = plan.Stubs,
        });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Apply a plan from project_add_test_plan. Same steps and rollback as project_add_confirm.")]
    public static async Task<string> ProjectAddTestConfirm(
        [Description("Repo root that holds .aidevhelpers/project-standards.json")] string root,
        [Description("Token returned by project_add_test_plan")] string token,
        CancellationToken ct = default)
    {
        var result = await AiDevHelpers.Helpers.ProjectHelper.ProjectAdder.ConfirmAsync(root, token, CommandSeam.Default, ct);
        return Json(new { ok = result.Ok, error = result.Error, changed = result.Changed, buildOutput = result.BuildOutput });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("List workloads. kind dotnet: installed .NET workloads from dotnet workload list. kind vs: Visual Studio instances from vswhere. Read only.")]
    public static async Task<string> WorkloadList(
        [Description("dotnet or vs")] string kind,
        CancellationToken ct = default)
    {
        if (string.Equals(kind, "vs", StringComparison.OrdinalIgnoreCase))
        {
            var instances = await RunVswhere(["-products", "*"], ct);
            return instances.ok
                ? Json(new { ok = true, kind = "vs", count = instances.items!.Count, items = instances.items })
                : Json(new { ok = false, kind = "vs", error = instances.error });
        }

        var list = await CommandSeam.Default(new CommandRequest { FileName = "dotnet", Arguments = ["workload", "list"], Timeout = TimeSpan.FromMinutes(2) }, ct);
        if (!list.Success)
        {
            return Json(new { ok = false, kind = "dotnet", error = list.LaunchError ?? (string.IsNullOrWhiteSpace(list.StdErr) ? list.StdOut : list.StdErr).Trim() });
        }

        var parsed = DotnetWorkloadParser.ParseInstalled(list.StdOut);
        return parsed.Ok
            ? Json(new { ok = true, kind = "dotnet", count = parsed.Items.Count, items = parsed.Items })
            : Json(new { ok = false, kind = "dotnet", error = parsed.Error });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Check required workloads are present. kind dotnet: give workloads or a projectType (dotnet new short name); missing ones are listed. kind vs: give workload ids; each is checked with vswhere -requires. Read only.")]
    public static async Task<string> WorkloadCheck(
        [Description("dotnet or vs")] string kind,
        [Description("Workload ids to check")] string[]? workloads = null,
        [Description("dotnet new short name; its workloads are added to the check (dotnet only)")] string? projectType = null,
        CancellationToken ct = default)
    {
        var required = (workloads ?? []).ToList();
        if (projectType is not null)
        {
            required.AddRange(AiDevHelpers.Helpers.ProjectHelper.WorkloadCheck.ForProjectType(projectType));
        }

        if (string.Equals(kind, "vs", StringComparison.OrdinalIgnoreCase))
        {
            var missing = new List<string>();
            foreach (var id in required.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var found = await RunVswhere(["-products", "*", "-requires", id], ct);
                if (!found.ok)
                {
                    return Json(new { ok = false, kind = "vs", error = found.error });
                }

                if (found.items!.Count == 0)
                {
                    missing.Add(id);
                }
            }

            return Json(new { ok = missing.Count == 0, kind = "vs", required = required.Distinct(StringComparer.OrdinalIgnoreCase), missing });
        }

        var list = await CommandSeam.Default(new CommandRequest { FileName = "dotnet", Arguments = ["workload", "list"], Timeout = TimeSpan.FromMinutes(2) }, ct);
        if (!list.Success)
        {
            return Json(new { ok = false, kind = "dotnet", error = list.LaunchError ?? (string.IsNullOrWhiteSpace(list.StdErr) ? list.StdOut : list.StdErr).Trim() });
        }

        var parsed = DotnetWorkloadParser.ParseInstalled(list.StdOut);
        if (!parsed.Ok)
        {
            return Json(new { ok = false, kind = "dotnet", error = parsed.Error });
        }

        var gap = AiDevHelpers.Helpers.ProjectHelper.WorkloadCheck.Missing(required, parsed.Items.Select(w => w.Id));
        return Json(new { ok = gap.Count == 0, kind = "dotnet", required = required.Distinct(StringComparer.OrdinalIgnoreCase), missing = gap });
    }

    private static readonly AiDevHelpers.MCP.Core.Services.WorkloadInstallService Installs = new(new ProcessElevRunner());

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan installing a .NET workload from the helper's table (maui, android, ios, wasm-tools) with dotnet workload install. Runs elevated (UAC). Writes nothing; returns a token for workload_install_confirm after the user says yes in chat.")]
    public static async Task<string> WorkloadInstallPlan(
        [Description("A workload name from the table, e.g. maui")] string workload,
        CancellationToken ct = default)
    {
        var list = await CommandSeam.Default(new CommandRequest { FileName = "dotnet", Arguments = ["workload", "list"], Timeout = TimeSpan.FromMinutes(2) }, ct);
        if (!list.Success)
        {
            return Json(new { ok = false, error = list.LaunchError ?? (string.IsNullOrWhiteSpace(list.StdErr) ? list.StdOut : list.StdErr).Trim() });
        }

        var installed = DotnetWorkloadParser.ParseInstalled(list.StdOut);
        if (!installed.Ok)
        {
            return Json(new { ok = false, error = installed.Error });
        }

        var outcome = Installs.Plan(workload, installed.Items.Select(w => w.Id).ToList());
        return Json(new
        {
            ok = outcome.Ok,
            message = outcome.Message,
            error = outcome.Error,
            token = outcome.Plan?.Token,
            command = outcome.Plan?.Command,
            expiresUtc = outcome.Plan?.ExpiresUtc,
        });
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [ToolCategory("install-setup")]
    [DangerousTool]
    [Description("Run a workload install planned by workload_install_plan, through the elevated helper. Single use; expires after 15 minutes.")]
    public static async Task<string> WorkloadInstallConfirm(
        [Description("Token returned by workload_install_plan")] string token,
        CancellationToken ct = default)
    {
        var outcome = await Installs.ConfirmAsync(token, ct);
        return Json(new { ok = outcome.Ok, message = outcome.Message, error = outcome.Error, exitCode = outcome.ExitCode, output = outcome.Output });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan installing a template source with dotnet new install: a NuGet package id (optionally id::version), an absolute local folder or .nupkg, or an https git URL. Writes nothing. Show the user the exact command and the trust note, and wait for a yes; returns a token for template_install_confirm.")]
    public static Task<string> TemplateInstallPlan(
        [Description("Package id, absolute local path, or https git URL")] string source)
    {
        var outcome = AiDevHelpers.Helpers.ProjectHelper.TemplateSourceInstall.Plan(source);
        return Task.FromResult(Json(new
        {
            ok = outcome.Ok,
            error = outcome.Error,
            token = outcome.Plan?.Token,
            command = outcome.Plan?.Command,
            form = outcome.Plan?.Form.ToString(),
            note = outcome.Ok ? Strings.Get("TemplateSourceTrust") : null,
        }));
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [ToolCategory("install-setup")]
    [DangerousTool]
    [Description("Run a template install planned by template_install_plan. Runs dotnet new install for the planned source only. Single use; expires after 15 minutes.")]
    public static async Task<string> TemplateInstallConfirm(
        [Description("Token returned by template_install_plan")] string token,
        CancellationToken ct = default)
    {
        var outcome = await AiDevHelpers.Helpers.ProjectHelper.TemplateSourceInstall.ConfirmAsync(token, CommandSeam.Default, ct);
        return Json(new { ok = outcome.Ok, error = outcome.Error, output = outcome.Output });
    }

    /// <summary>Runs vswhere from the Visual Studio Installer folder and parses its JSON.</summary>
    private static async Task<(bool ok, List<AiDevHelpers.Helpers.ProjectHelper.VsInstance>? items, string? error)> RunVswhere(string[] arguments, CancellationToken ct)
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        var args = arguments.Concat(["-format", "json"]).ToList();
        var run = await CommandSeam.Default(new CommandRequest { FileName = exe, Arguments = args, Timeout = TimeSpan.FromMinutes(2) }, ct);
        if (!run.Success)
        {
            return (false, null, run.LaunchError ?? (string.IsNullOrWhiteSpace(run.StdErr) ? run.StdOut : run.StdErr).Trim());
        }

        var parsed = VswhereParser.Parse(run.StdOut.Length == 0 ? "[]" : run.StdOut);
        return parsed.Ok ? (true, parsed.Items.ToList(), null) : (false, null, parsed.Error);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
