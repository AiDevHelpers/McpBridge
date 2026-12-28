using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Helpers.ModelServerHelper;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Plan documents under docs/plans: create one with its units, read it back, and set a unit's status.</summary>
[ToolCategory("planning")]
[McpServerToolType]
internal sealed class PlanTools(IOptions<CodeWorkOptions> codeWork, IOptions<ModelServerOptions> models, IOptions<PlanOptions> planOptions)
{
    private const int ReviewTimeoutSeconds = 120;

    private static readonly Lazy<ModelServerGenerator> SharedGenerator = new(() => ModelServerGenerator.CreateDefault());

    /// <summary>Test seam: replaces the shared generator used by review.</summary>
    internal static Func<ModelServerGenerator>? GeneratorFactory { get; set; }

    private static ModelServerGenerator Generator() => GeneratorFactory?.Invoke() ?? SharedGenerator.Value;

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description(
        "Plan documents in docs/plans/<name>.md of a repo: a title and numbered units, each with a status. Actions, in the usual order:\n" +
        "- create: a new draft plan from title and units. Each unit's body lists its steps as checkbox lines (- [ ] ...). Refuses a name that exists.\n" +
        "- read: the units with their statuses.\n" +
        "- review: with unit, reviews that unit on the difficult model. With unit 0, asks it which units must finish before each other unit can start. A reply with handoff true holds a prompt: run it on the named model, then call review again with the answer in findings.\n" +
        "- approve: draft to approved. Only after the person approves the plan.\n" +
        "- implement: writes the steps file docs/plans/implement-<name>.md, one major section per unit with its steps. Needs an approved plan and the worktree and branch you created.\n" +
        "- next: what to do now: ready (units that can start), running, blocked, maxConcurrent, concurrencyReviewed, and orchestrator, the model that runs each unit (orchestratorError when none can).\n" +
        "- set_status: sets a unit to pending, in progress, done or held. In progress needs a current review, finished dependencies and a free place under maxConcurrent.\n" +
        "- consult: asks the difficult model a question about one unit. The plan does not change. It can answer with a handoff too.\n" +
        "- revise: replaces the units that are not done, with a reason. Refused while a unit is in progress. Run the unit 0 review again afterwards.\n" +
        "- archive: moves a done plan to docs/plans/archived.\n" +
        "Every change that succeeds is committed to the repo at root, with only the plan's own files; the reply gives the commit, or a commitWarning when it could not be made.\n" +
        "A refused call returns ok false and an error.")]
    public async Task<string> Plan(
        [Description("Repo root")] string root,
        [Description("Every action: create, read, approve, next, revise, archive, implement, review, consult or set_status")] string action,
        [Description("Plan name: lowercase letters, digits and hyphens, e.g. 2026-12-15-repo-management")] string name,
        [Description("Plan title (create)")] string? title = null,
        [Description("Units as a JSON array of {title, body}; each body lists the unit's steps as - [ ] lines (create, revise)")] string? units = null,
        [Description("Unit number, from 1 (review, consult and set_status). For review, 0 means the review of which units can run at the same time")] int? unit = null,
        [Description("New status for the unit (set_status): pending, in progress, done or held")] string? status = null,
        [Description("The calling AI's review findings for a chat-type difficult model (review); for the concurrency review (unit 0), the JSON array of {unit, dependsOn}")] string? findings = null,
        [Description("Why the plan changes (revise): kept in a Change line")] string? reason = null,
        [Description("Worktree path the calling AI created for the plan (implement)")] string? worktree = null,
        [Description("Branch of that worktree (implement)")] string? branch = null,
        [Description("Commit that finished a unit (set_status done)")] string? commit = null,
        [Description("Set true when a clarifying question was asked in the unit, false to clear it (set_status)")] bool? questions = null,
        [Description("The stuck orchestrator's question, with what it tried (consult)")] string? question = null,
        [Description("Review stage for a re-review pass (recheck): plan or implementation")] string? stage = null,
        [Description("Set true only after the person says yes to looping again past the limit (recheck): restarts that stage's pass count")] bool? resetLoop = null,
        [Description("Context text to record (context): the goal of the plan, or the problem areas flagged before a new loop set")] string? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = action switch
            {
                "create" => PlanDocument.Create(root, name, title, units),
                "read" => PlanDocument.Read(root, name),
                "set_status" => PlanDocument.SetStatus(root, name, unit ?? 0, status, commit, questions, planOptions.Value.MaxConcurrentUnits),
                "implement" => Implement(root, name, worktree, branch),
                "review" => unit switch
                {
                    null => PlanDocument.Fail(Strings.Get("PlanReviewNeedsUnit")),
                    0 => await ReviewConcurrency(root, name, findings, cancellationToken),
                    _ => await Review(root, name, unit.Value, findings, cancellationToken),
                },
                "consult" => await Consult(root, name, unit ?? 0, question, cancellationToken),
                "approve" => PlanDocument.Approve(root, name),
                "convert" => await Convert(root, name, findings, cancellationToken),
                "range" => PlanDocument.Range(root, name),
                "context" => PlanDocument.AddContext(root, name, stage, context),
                "recheck" => PlanDocument.Recheck(root, name, stage, new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewRecheckLimit(), resetLoop == true),
                "next" => NextUnit(root, name),
                "revise" => PlanDocument.Revise(root, name, units, reason),
                "archive" => PlanDocument.Archive(root, name),
                _ => Json(new { ok = false, error = Strings.Format("PlanUnknownAction", action) }),
            };
            return PlanGit.Record(root, name, action, unit ?? 0, status, result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    /// <summary>The model that runs each unit: the orchestrator type must resolve to a chat target. Error when it cannot.</summary>
    private (string? ModelType, string? Model, string? Error) Orchestrator()
    {
        var typeName = planOptions.Value.OrchestratorModelType;
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return (null, null, Strings.Get("PlanOrchestratorNotSet"));
        }

        var route = ModelRouter.Resolve(typeName, models.Value.ToRoutes());
        if (!route.Ok)
        {
            return (null, null, route.Error);
        }

        if (route.Target != ModelRouter.ChatTarget)
        {
            return (null, null, Strings.Format("PlanOrchestratorNotChat", typeName));
        }

        return (typeName, route.Model, null);
    }

    /// <summary>The difficult model route for review and consult. An unset type is an error, as is an unresolved one.</summary>
    private RouteChoice DifficultRoute()
    {
        var typeName = codeWork.Value.DifficultModelType;
        return string.IsNullOrWhiteSpace(typeName)
            ? new RouteChoice(false, null, null, Strings.Get("PlanReviewNoModelType"))
            : ModelRouter.Resolve(typeName, models.Value.ToRoutes());
    }

    private string NextUnit(string root, string name)
    {
        var orchestrator = Orchestrator();
        return PlanDocument.Next(root, name, orchestrator.ModelType, orchestrator.Model, orchestrator.Error, planOptions.Value.MaxConcurrentUnits);
    }

    /// <summary>Resolves the orchestrator before anything is written, so a bad type leaves the plan and the steps file alone.</summary>
    private string Implement(string root, string name, string? worktree, string? branch)
    {
        var orchestrator = Orchestrator();
        if (orchestrator.Error is not null)
        {
            return PlanDocument.Fail(orchestrator.Error);
        }

        return PlanDocument.Implement(root, name, worktree, branch, orchestrator.ModelType!, orchestrator.Model!, planOptions.Value.MaxConcurrentUnits);
    }

    private async Task<string> Consult(string root, string name, int unit, string? question, CancellationToken ct)
    {
        if (!PlanDocument.TryLoad(root, name, out _, out var text, out var error))
        {
            return PlanDocument.Fail(error);
        }

        var unitTitle = PlanDocument.UnitTitle(text, unit);
        if (unitTitle is null)
        {
            return PlanDocument.Fail(Strings.Format("PlanUnitMissing", unit));
        }

        if (string.IsNullOrWhiteSpace(question))
        {
            return PlanDocument.Fail(Strings.Get("PlanConsultNeedsQuestion"));
        }

        var typeName = codeWork.Value.DifficultModelType;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var unitBody = PlanDocument.UnitBody(lines, PlanDocument.UnitIndex(lines, unit));
        var request = Strings.Format("PlanConsultRequest", unit, unitTitle, unitBody, question.Trim());

        return await AskDifficult(request, null,
            route => Json(new { ok = true, handoff = true, unit, modelType = typeName, model = route.Model, prompt = Strings.Format("HandoffPrompt", route.Model, request) }),
            (route, answer) => Json(new { ok = true, unit, modelType = typeName, model = route.Model, answer }),
            Strings.Get("PlanConsultEmpty"), ct);
    }

    /// <summary>
    /// Converts an approved plan into an implementation plan: sends the plan with plan.implementationPrompt to the difficult model and saves the reply as
    /// docs/plans/converted-&lt;name&gt;.md. A chat type hands off, unless the calling AI sends its reply back as findings. Nothing is written on a refusal or a reply with no units.
    /// </summary>
    private async Task<string> Convert(string root, string name, string? findings, CancellationToken ct)
    {
        if (!PlanDocument.TryLoad(root, name, out _, out var text, out var error))
        {
            return PlanDocument.Fail(error);
        }

        if (!PlanDocument.IsApproved(text))
        {
            return PlanDocument.Fail(Strings.Get("PlanConvertNotApproved"));
        }

        var typeName = codeWork.Value.DifficultModelType;
        var implementationPrompt = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ImplementationPrompt();
        var request = implementationPrompt + "\n\n" + text;

        return await AskDifficult(request, findings,
            route => Json(new { ok = true, handoff = true, modelType = typeName, model = route.Model, prompt = Strings.Format("HandoffPrompt", route.Model, request) }),
            (route, reply) => RecordConverted(root, name, route.Model!, reply),
            Strings.Get("PlanReviewEmpty"), ct);
    }

    private static string RecordConverted(string root, string name, string model, string reply)
    {
        var error = PlanDocument.WriteConverted(root, name, reply);
        return error is null
            ? Json(new { ok = true, model, units = PlanDocument.CountUnits(reply), path = Path.Combine("docs", "plans", "converted-" + name + ".md"), recorded = true })
            : PlanDocument.Fail(error);
    }

    /// <summary>The concurrency review (unit 0): asks the difficult model which units must finish before each unit can start.</summary>
    private async Task<string> ReviewConcurrency(string root, string name, string? findings, CancellationToken ct)
    {
        if (!PlanDocument.TryLoad(root, name, out var path, out var text, out var error))
        {
            return PlanDocument.Fail(error);
        }

        var typeName = codeWork.Value.DifficultModelType;
        var request = PlanDocument.ConcurrencyRequest(text);
        return await AskDifficult(request, findings,
            route => Json(new { ok = true, handoff = true, unit = 0, modelType = typeName, model = route.Model, prompt = Strings.Format("HandoffPrompt", route.Model, request) }),
            (route, reply) => RecordConcurrency(path, route.Model!, reply),
            Strings.Get("PlanReviewEmpty"), ct);
    }

    private async Task<string> Review(string root, string name, int unit, string? findings, CancellationToken ct)
    {
        if (!PlanDocument.TryLoad(root, name, out var path, out var text, out var error))
        {
            return PlanDocument.Fail(error);
        }

        var unitTitle = PlanDocument.UnitTitle(text, unit);
        if (unitTitle is null)
        {
            return PlanDocument.Fail(Strings.Format("PlanUnitMissing", unit));
        }

        if (!PlanDocument.HasGoal(root, name))
        {
            return PlanDocument.Fail(Strings.Get("PlanContextNeedsGoal"));
        }

        var typeName = codeWork.Value.DifficultModelType;
        var reviewPrompt = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewPrompt();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var promptHash = PlanDocument.ReviewHash(reviewPrompt, lines, PlanDocument.UnitIndex(lines, unit));
        var unitBody = PlanDocument.UnitBody(lines, PlanDocument.UnitIndex(lines, unit));
        var requestTemplate = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewRequestTemplate();
        var request = string.Format(requestTemplate, reviewPrompt + PlanDocument.ContextBrief(root, name), unit, unitTitle, unitBody);

        return await AskDifficult(request, findings,
            route => Json(new { ok = true, handoff = true, unit, modelType = typeName, model = route.Model, promptHash, prompt = Strings.Format("HandoffPrompt", route.Model, request) }),
            (route, reply) => Record(path, unit, route.Model!, promptHash, reply),
            Strings.Get("PlanReviewEmpty"), ct);
    }

    /// <summary>
    /// The flow consult and both reviews share, once the request is built: resolves the difficult route (an error when unset or unresolved). A chat type hands off,
    /// unless the calling AI already sent findings, which go to onReply. A router type generates the reply, and onReply records or returns it.
    /// </summary>
    private async Task<string> AskDifficult(string request, string? findings, Func<RouteChoice, string> handoff, Func<RouteChoice, string, string> onReply, string emptyError, CancellationToken ct)
    {
        var route = DifficultRoute();
        if (!route.Ok)
        {
            return PlanDocument.Fail(route.Error!);
        }

        if (route.Target == ModelRouter.ChatTarget)
        {
            return string.IsNullOrWhiteSpace(findings) ? handoff(route) : onReply(route, findings);
        }

        var reply = await Generator().GenerateAsync(route.Model!, request, null, ReviewTimeoutSeconds, ct);
        if (!reply.Ok)
        {
            return PlanDocument.Fail(reply.Error ?? emptyError);
        }

        return string.IsNullOrWhiteSpace(reply.Text) ? PlanDocument.Fail(emptyError) : onReply(route, reply.Text);
    }

    private static string Record(string path, int unit, string model, string promptHash, string findings)
    {
        var error = PlanDocument.WriteReview(path, unit, model, promptHash, findings);
        return error is null ? Json(new { ok = true, unit, model, promptHash, recorded = true }) : PlanDocument.Fail(error);
    }

    private static string RecordConcurrency(string path, string model, string reply)
    {
        var error = PlanDocument.WriteConcurrency(path, reply);
        return error is null ? Json(new { ok = true, unit = 0, model, recorded = true }) : PlanDocument.Fail(error);
    }

    internal static string Json(object value) => JsonSerializer.Serialize(value);
}
