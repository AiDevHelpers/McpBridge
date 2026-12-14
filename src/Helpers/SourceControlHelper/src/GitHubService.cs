using System.Text.Json;
using System.Text.RegularExpressions;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;

namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>Runs the GitHub CLI (gh). Injected so tests can see the exact arguments.</summary>
public interface IGhRunner
{
    Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default);
}

/// <summary>Runs gh.exe through the shared Common runner. A missing gh is reported as a failed result, not an exception.</summary>
public sealed class ProcessGhRunner : IGhRunner
{
    public async Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
        ToResult(await CommandRunner.RunAsync(BuildRequest(workingDirectory, arguments), ct));

    // Plain and non-interactive: no prompts, update notices, colour or pager, and bounded time and output.
    public static CommandRequest BuildRequest(string workingDirectory, IReadOnlyList<string> arguments) => new()
    {
        FileName = "gh",
        Arguments = arguments,
        WorkingDirectory = workingDirectory,
        Timeout = TimeSpan.FromMinutes(2),
        NoOutputTimeout = TimeSpan.FromMinutes(1),
        MaxOutputChars = 2_000_000,
        Environment = new Dictionary<string, string?>
        {
            ["GH_PROMPT_DISABLED"] = "1",
            ["GH_NO_UPDATE_NOTIFIER"] = "1",
            ["GH_NO_EXTENSION_UPDATE_NOTIFIER"] = "1",
            ["NO_COLOR"] = "1",
            ["GH_PAGER"] = "cat",
        },
    };

    public static GitResult ToResult(CommandResult result)
    {
        if (!result.Launched)
        {
            return new GitResult(false, -1, Strings.Get("GhNotFound"));
        }

        if (result.TimedOut || result.Silent)
        {
            return new GitResult(false, -1, Strings.Get("GhTimedOut") + result.StdOut + result.StdErr);
        }

        return new GitResult(result.Success, result.ExitCode, result.StdOut + result.StdErr, result.StdOut, result.StdErr);
    }
}

/// <summary>One CI check of a pull request. <see cref="Bucket"/> is gh's grouping: pass, fail, pending, skipping or cancel.</summary>
public sealed record CheckStatus(string Name, string State, string Bucket, string? Link);

/// <summary>The checks of a pull request, or <see cref="Error"/> when gh gave none.</summary>
public sealed record ChecksResult(IReadOnlyList<CheckStatus> Checks, string? Error);

/// <summary>The first failing job of a pull request and the error lines of its log.</summary>
public sealed record CiFailure(string? Job, string? RunId, IReadOnlyList<string> Lines, string? Error);

/// <summary>
/// What GitHub says protects the named branches. Checked is false when gh could not answer for any branch (missing, signed out,
/// no access): that is "not checked", never "no protections". Error names the first failure.
/// </summary>
public sealed record LiveResult(bool Checked, IReadOnlyList<string> ProtectedBranches, IReadOnlyList<string> RequiredChecks, string? Error);

/// <summary>Read-only pull request checks and failed CI logs, over gh.</summary>
public sealed partial class GitHubService(IGhRunner gh)
{
    public async Task<ChecksResult> ChecksAsync(string repoPath, int pr, CancellationToken ct = default)
    {
        // gh exits 1 for failing checks and 8 for pending ones, and still prints the JSON, so the output decides.
        var result = await gh.RunAsync(repoPath, ["pr", "checks", pr.ToString(System.Globalization.CultureInfo.InvariantCulture), "--json", "name,state,bucket,link"], ct);
        var text = result.Output.Trim();
        if (!text.StartsWith('['))
        {
            return new ChecksResult([], string.IsNullOrWhiteSpace(text) ? Strings.Format("GhFailedSilently", result.ExitCode) : text);
        }

        var checks = new List<CheckStatus>();
        using var doc = JsonDocument.Parse(text);
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            checks.Add(new CheckStatus(
                Text(item, "name") ?? string.Empty,
                Text(item, "state") ?? string.Empty,
                Text(item, "bucket") ?? string.Empty,
                Text(item, "link")));
        }

        return new ChecksResult(checks, null);
    }

    /// <summary>
    /// Reads the branch protection and the active rulesets for each branch name (no wildcards). A branch counts as protected when
    /// either says it is. Read only.
    /// </summary>
    public async Task<LiveResult> LivePolicyAsync(string repoPath, IReadOnlyList<string> branches, CancellationToken ct = default)
    {
        var protectedBranches = new List<string>();
        var checks = new List<string>();
        var answered = false;
        string? error = null;

        foreach (var branch in branches.Where(b => !string.IsNullOrWhiteSpace(b) && !b.Contains('*')).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = Uri.EscapeDataString(branch);
            var isProtected = false;

            var protection = await gh.RunAsync(repoPath, ["api", $"repos/{{owner}}/{{repo}}/branches/{name}/protection"], ct);
            if (TryJson(protection.Output, out var protectionDoc))
            {
                using (protectionDoc)
                {
                    if (protectionDoc.RootElement.ValueKind == JsonValueKind.Object && protectionDoc.RootElement.TryGetProperty("url", out _))
                    {
                        answered = true;
                        isProtected = GatesPush(protectionDoc.RootElement);
                        checks.AddRange(ProtectionChecks(protectionDoc.RootElement));
                    }
                    else if (IsNotProtected(protectionDoc.RootElement))
                    {
                        answered = true;
                    }
                    else
                    {
                        error ??= protection.Output.Trim();
                    }
                }
            }
            else
            {
                error ??= string.IsNullOrWhiteSpace(protection.Output) ? Strings.Format("GhFailedSilently", protection.ExitCode) : protection.Output.Trim();
            }

            var rules = await gh.RunAsync(repoPath, ["api", $"repos/{{owner}}/{{repo}}/rules/branches/{name}"], ct);
            if (TryJson(rules.Output, out var rulesDoc))
            {
                using (rulesDoc)
                {
                    if (rulesDoc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        answered = true;
                        foreach (var rule in rulesDoc.RootElement.EnumerateArray())
                        {
                            var type = Text(rule, "type");
                            if (type is "pull_request" or "required_status_checks" or "deletion" or "non_fast_forward" or "update")
                                isProtected = true;

                            if (type == "required_status_checks")
                                checks.AddRange(RulesetChecks(rule));
                        }
                    }
                    else
                    {
                        error ??= rules.Output.Trim();
                    }
                }
            }
            else
            {
                error ??= string.IsNullOrWhiteSpace(rules.Output) ? Strings.Format("GhFailedSilently", rules.ExitCode) : rules.Output.Trim();
            }

            if (isProtected)
                protectedBranches.Add(branch);
        }

        return new LiveResult(answered, protectedBranches, checks.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), answered ? null : error);
    }

    private static bool TryJson(string text, out JsonDocument doc)
    {
        var trimmed = text.Trim();
        try
        {
            doc = JsonDocument.Parse(trimmed.StartsWith('{') || trimmed.StartsWith('[') ? trimmed : "null");
            return doc.RootElement.ValueKind != JsonValueKind.Null;
        }
        catch (JsonException)
        {
            doc = JsonDocument.Parse("null");
            return false;
        }
    }

    // gh prints the API's 404 body ("Branch not protected") and exits 1.
    private static bool IsNotProtected(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && Text(root, "message") is { } message && message.Contains("not protected", StringComparison.OrdinalIgnoreCase);

    // A protection that only limits force pushes or deletions does not stop a push or merge, so it does not make the branch protected.
    private static bool GatesPush(JsonElement root) =>
        Present(root, "required_pull_request_reviews") || Present(root, "required_status_checks") || Present(root, "restrictions")
        || (root.TryGetProperty("enforce_admins", out var admins) && admins.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True);

    private static bool Present(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.False);

    private static IEnumerable<string> ProtectionChecks(JsonElement root)
    {
        if (!root.TryGetProperty("required_status_checks", out var required) || required.ValueKind != JsonValueKind.Object)
            yield break;

        if (required.TryGetProperty("contexts", out var contexts) && contexts.ValueKind == JsonValueKind.Array)
        {
            foreach (var context in contexts.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.String))
                yield return context.GetString()!;
        }

        if (required.TryGetProperty("checks", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var check in list.EnumerateArray().Select(c => Text(c, "context")).OfType<string>())
                yield return check;
        }
    }

    private static IEnumerable<string> RulesetChecks(JsonElement rule)
    {
        if (!rule.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("required_status_checks", out var list) || list.ValueKind != JsonValueKind.Array)
            yield break;

        foreach (var check in list.EnumerateArray().Select(c => Text(c, "context")).OfType<string>())
            yield return check;
    }

    public async Task<CiFailure> CiFailureAsync(string repoPath, int pr, int maxLines = 40, CancellationToken ct = default)
    {
        var checks = await ChecksAsync(repoPath, pr, ct);
        if (checks.Error is not null)
        {
            return new CiFailure(null, null, [], checks.Error);
        }

        var failed = checks.Checks.FirstOrDefault(c => c.Bucket == "fail");
        if (failed is null)
        {
            return new CiFailure(null, null, [], Strings.Get("NoFailingCheck"));
        }

        var runId = failed.Link is null ? null : RunId().Match(failed.Link) is { Success: true } m ? m.Groups["id"].Value : null;
        if (runId is null)
        {
            return new CiFailure(failed.Name, null, [], Strings.Format("NoRunLink", failed.Name));
        }

        var log = await gh.RunAsync(repoPath, ["run", "view", runId, "--log-failed"], ct);
        var lines = Ansi().Replace(log.Output, string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r'))
            .ToList();
        var errors = lines.Where(l => ErrorLine().IsMatch(l)).Take(maxLines).ToList();
        var picked = errors.Count > 0 ? errors : lines.TakeLast(maxLines).ToList();
        return new CiFailure(failed.Name, runId, picked, log.Ok || picked.Count > 0 ? null : Strings.Format("GhFailedSilently", log.ExitCode));
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"/actions/runs/(?<id>\d+)")]
    private static partial Regex RunId();

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex Ansi();

    [GeneratedRegex(@"error|##\[error\]|FAILED|\[FAIL\]", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorLine();
}

/// <summary>Branch, tag and workflow names: no leading dash, no "..", no spaces, only letters, digits, '/', '.', '_' and '-'.</summary>
public static class RefName
{
    public static bool IsValid(string name) =>
        name.Length > 0 && !name.StartsWith('-') && !name.Contains("..", StringComparison.Ordinal)
        && name.All(c => char.IsLetterOrDigit(c) || c is '/' or '.' or '_' or '-');
}

/// <summary>One read command. Number, Target, Query and Limit are used only by the actions that take them.</summary>
public sealed record GhReadRequest(string Group, string Action, int? Number = null, string? Target = null, string? Query = null, int? Limit = null);

/// <summary>
/// Builds the argument list for a read-only gh command. Only the groups and actions listed here can be built. Each value is
/// checked before it is placed, and free text goes after "--" so it can never be read as a flag.
/// </summary>
public static class GhCatalog
{
    /// <summary>The gh verb of every read action: the word after the group. Search uses its subcommand.</summary>
    public static readonly IReadOnlySet<string> ReadVerbs = new HashSet<string>(StringComparer.Ordinal)
    {
        "view", "list", "checks", "diff", "repos", "issues", "prs",
    };

    /// <summary>Flags that read or write local files, open a browser or editor, block, or retarget the repo or host.</summary>
    public static readonly IReadOnlySet<string> BannedFlags = new HashSet<string>(StringComparer.Ordinal)
    {
        "--body-file", "-F", "--notes-file", "--input", "--web", "--editor", "--watch", "--interactive", "-i",
        "--hostname", "--template", "--output", "-o", "-R", "--repo", "--admin",
    };

    private const string PrView = "number,title,state,baseRefName,headRefName,headRefOid,isDraft,mergeable,reviewDecision,url,body";
    private const string PrList = "number,title,state,baseRefName,headRefName,isDraft,url";
    private const string PrChecks = "name,state,bucket,link";
    private const string IssueView = "number,title,state,body,url,labels,assignees";
    private const string IssueList = "number,title,state,url,labels";
    private const string RunView = "databaseId,name,status,conclusion,headBranch,event,url";
    private const string RunList = "databaseId,name,status,conclusion,headBranch,event,createdAt";
    private const string WorkflowFields = "id,name,state,path";
    private const string ReleaseList = "tagName,name,isDraft,isPrerelease,publishedAt";
    private const string ReleaseView = "tagName,name,body,isDraft,isPrerelease,publishedAt,url";
    private const string RepoView = "name,description,defaultBranchRef,visibility,url,isArchived";
    private const string LabelList = "name,description,color";
    private const string RepoSearch = "fullName,description,url,isPrivate";
    private const string ItemSearch = "number,title,repository,url,state";

    public static IReadOnlyList<string> BuildRead(GhReadRequest request) =>
        (request.Group, request.Action) switch
        {
            ("pr", "view") => ["pr", "view", Number(request), "--json", PrView],
            ("pr", "list") => ["pr", "list", "--json", PrList, .. LimitFlag(request.Limit)],
            ("pr", "checks") => ["pr", "checks", Number(request), "--json", PrChecks],
            ("pr", "diff") => ["pr", "diff", Number(request)],
            ("issue", "view") => ["issue", "view", Number(request), "--json", IssueView],
            ("issue", "list") => ["issue", "list", "--json", IssueList, .. LimitFlag(request.Limit)],
            ("run", "view") => ["run", "view", Number(request), "--json", RunView],
            ("run", "view_log_failed") => ["run", "view", Number(request), "--log-failed"],
            ("run", "list") => ["run", "list", "--json", RunList, .. LimitFlag(request.Limit)],
            ("workflow", "list") => ["workflow", "list", "--json", WorkflowFields],
            ("workflow", "view") => ["workflow", "view", Name(request), "--json", WorkflowFields],
            ("release", "list") => ["release", "list", "--json", ReleaseList, .. LimitFlag(request.Limit)],
            ("release", "view") => ["release", "view", Name(request), "--json", ReleaseView],
            ("repo", "view") => ["repo", "view", "--json", RepoView],
            ("label", "list") => ["label", "list", "--json", LabelList, .. LimitFlag(request.Limit)],
            ("search", "repos") => ["search", "repos", "--json", RepoSearch, .. LimitFlag(request.Limit), "--", Query(request)],
            ("search", "issues") => ["search", "issues", "--json", ItemSearch, .. LimitFlag(request.Limit), "--", Query(request)],
            ("search", "prs") => ["search", "prs", "--json", ItemSearch, .. LimitFlag(request.Limit), "--", Query(request)],
            _ => throw new ArgumentException(Strings.Format("GhActionUnknown", request.Group, request.Action), nameof(request)),
        };

    private static string Number(GhReadRequest request)
    {
        if (request.Number is not { } number || number < 1)
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhNumberRefused")), nameof(request));
        }

        return number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Name(GhReadRequest request)
    {
        if (request.Target is not { } name || !RefName.IsValid(name))
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhTargetRefused")), nameof(request));
        }

        return name;
    }

    private static string Query(GhReadRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhQueryEmpty")), nameof(request));
        }

        return request.Query;
    }

    private static IReadOnlyList<string> LimitFlag(int? limit)
    {
        if (limit is null)
        {
            return [];
        }

        if (limit is < 1 or > 100)
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhLimitRefused")));
        }

        return ["--limit=" + limit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)];
    }
}

/// <summary>
/// One gh write. Each action uses only the fields it takes. Name is a workflow, release tag or label; Ref is the branch a workflow runs on;
/// Target is the branch or commit a release tag is cut from; Topics is a comma-separated list; Color is six hex digits.
/// </summary>
public sealed record GhWriteRequest(
    string Group,
    string Action,
    int? Number = null,
    string? Title = null,
    string? Body = null,
    string? Base = null,
    string? Head = null,
    string? Method = null,
    string? Name = null,
    string? Ref = null,
    string? Target = null,
    string? Description = null,
    string? Topics = null,
    string? Color = null,
    string? NewName = null,
    IReadOnlyDictionary<string, string>? Inputs = null);

/// <summary>A gh write waiting for confirmation. Base and Head are the pull request's base branch and head commit at plan time; they are set for merge only.</summary>
public sealed record GhPendingWrite(string Token, string Action, int? Number, string Repo, string RepoPath, IReadOnlyList<string> Arguments, string Description, DateTime Created, string? Base = null, string? Head = null, string? RuleKey = null, string? RuleTarget = null, bool Overridden = false);

/// <summary>
/// Builds the argument list for a gh write. Only the actions listed here can be built. Text goes in --flag=value form, so it is one
/// argument; text that is empty or starts with '@' is refused. The merge head commit must be pinned by the caller.
/// </summary>
public static class GhWriteCatalog
{
    public static readonly IReadOnlySet<string> MergeMethods = new HashSet<string>(StringComparer.Ordinal) { "merge", "squash", "rebase" };

    /// <summary>Every write the catalog builds, as (group, action). Each one has a rule key or is on <see cref="NoRuleActions"/>.</summary>
    public static readonly IReadOnlyList<(string Group, string Action)> Actions =
    [
        ("pr", "create"), ("pr", "edit"), ("pr", "comment"), ("pr", "review_comment"), ("pr", "review_request_changes"), ("pr", "ready"), ("pr", "close"), ("pr", "reopen"), ("pr", "merge"),
        ("issue", "create"), ("issue", "edit"), ("issue", "comment"), ("issue", "close"), ("issue", "reopen"),
        ("run", "rerun"), ("run", "cancel"),
        ("workflow", "run"), ("workflow", "enable"), ("workflow", "disable"),
        ("release", "create"), ("release", "edit"), ("release", "delete"),
        ("repo", "edit"),
        ("label", "create"), ("label", "edit"), ("label", "delete"),
    ];

    /// <summary>Writes the repo rules do not look at: they change no branch, release tag or workflow run.</summary>
    public static readonly IReadOnlySet<(string Group, string Action)> NoRuleActions = new HashSet<(string, string)>
    {
        ("pr", "edit"), ("pr", "comment"), ("pr", "review_comment"), ("pr", "review_request_changes"), ("pr", "ready"), ("pr", "close"), ("pr", "reopen"),
        ("issue", "create"), ("issue", "edit"), ("issue", "comment"), ("issue", "close"), ("issue", "reopen"),
        ("run", "rerun"), ("run", "cancel"),
        ("workflow", "enable"), ("workflow", "disable"),
        ("release", "edit"),
        ("repo", "edit"),
        ("label", "create"), ("label", "edit"), ("label", "delete"),
    };

    /// <summary>The rule key, which is also the waiver key, or null for a write on the no-rule list. A key must have a case in <see cref="RuleGuard.CheckGh"/>.</summary>
    public static string? RuleKey(string group, string action) => (group, action) switch
    {
        ("pr", "merge") => "gh_pr_merge",
        ("pr", "create") => "gh_pr_create",
        ("release", "create") => "gh_release_create",
        ("workflow", "run") => "gh_workflow_run",
        ("release", "delete") => "gh_release_delete_tag",
        _ => null,
    };

    /// <summary>The branch or tag a rule is about: the pull request's base for a merge, else the requested branch, falling back to the repo's default branch.</summary>
    public static string? RuleTarget(GhWriteRequest request, string? baseRef, string? defaultBranch) => (request.Group, request.Action) switch
    {
        ("pr", "merge") => baseRef,
        ("pr", "create") => request.Base ?? defaultBranch,
        ("release", "create") => request.Target ?? defaultBranch,
        ("workflow", "run") => request.Ref ?? defaultBranch,
        ("release", "delete") => request.Name,
        _ => null,
    };

    public static IReadOnlyList<string> Build(GhWriteRequest request, string? pinnedHead = null) =>
        (request.Group, request.Action) switch
        {
            ("pr", "create") => ["pr", "create", "--title=" + Text(request.Title, "title"), .. Optional("--body=", request.Body), .. Optional("--base=", Ref(request.Base)), .. Optional("--head=", Ref(request.Head))],
            ("pr", "comment") => ["pr", "comment", Number(request), "--body=" + Text(request.Body, "body")],
            ("pr", "close") => ["pr", "close", Number(request)],
            ("pr", "reopen") => ["pr", "reopen", Number(request)],
            ("pr", "merge") => ["pr", "merge", Number(request), MethodFlag(request.Method), "--match-head-commit=" + Sha(pinnedHead)],
            ("issue", "create") => ["issue", "create", "--title=" + Text(request.Title, "title"), .. Optional("--body=", request.Body)],
            ("issue", "comment") => ["issue", "comment", Number(request), "--body=" + Text(request.Body, "body")],
            ("issue", "close") => ["issue", "close", Number(request)],
            ("issue", "reopen") => ["issue", "reopen", Number(request)],
            ("pr", "edit") => ["pr", "edit", Number(request), .. Changes(("--title=", request.Title), ("--body=", request.Body))],
            ("pr", "ready") => ["pr", "ready", Number(request)],
            ("pr", "review_comment") => ["pr", "review", Number(request), "--comment", "--body=" + Text(request.Body, "body")],
            ("pr", "review_request_changes") => ["pr", "review", Number(request), "--request-changes", "--body=" + Text(request.Body, "body")],
            ("issue", "edit") => ["issue", "edit", Number(request), .. Changes(("--title=", request.Title), ("--body=", request.Body))],
            ("run", "rerun") => ["run", "rerun", Number(request)],
            ("run", "cancel") => ["run", "cancel", Number(request)],
            ("workflow", "run") => ["workflow", "run", Positional(request.Name), .. Optional("--ref=", Ref(request.Ref)), .. RawFields(request.Inputs)],
            ("workflow", "enable") => ["workflow", "enable", Positional(request.Name)],
            ("workflow", "disable") => ["workflow", "disable", Positional(request.Name)],
            ("release", "create") => ["release", "create", Tag(request.Name), .. Optional("--title=", request.Title), .. Optional("--notes=", request.Body), .. Optional("--target=", Ref(request.Target))],
            ("release", "edit") => ["release", "edit", Tag(request.Name), .. Changes(("--title=", request.Title), ("--notes=", request.Body))],
            ("release", "delete") => ["release", "delete", Tag(request.Name), "--yes"],
            ("repo", "edit") => ["repo", "edit", .. Changes(("--description=", request.Description), ("--add-topic=", Topics(request.Topics)))],
            ("label", "create") => ["label", "create", Positional(request.Name), "--color=" + Color(request.Color), .. Optional("--description=", request.Description)],
            ("label", "edit") => ["label", "edit", Positional(request.Name), .. Changes(("--name=", request.NewName), ("--color=", request.Color is null ? null : Color(request.Color)), ("--description=", request.Description))],
            ("label", "delete") => ["label", "delete", Positional(request.Name), "--yes"],
            _ => throw new ArgumentException(Strings.Format("GhWriteActionUnknown", request.Group, request.Action), nameof(request)),
        };

    // Each workflow input as --raw-field=key=value. The key is a plain name; the value is one line of text.
    private static IReadOnlyList<string> RawFields(IReadOnlyDictionary<string, string>? inputs)
    {
        if (inputs is null)
        {
            return [];
        }

        return [.. inputs.Select(input =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(input.Key, @"^[A-Za-z0-9_-]+$"))
            {
                throw new ArgumentException(Strings.Format("GhInputKeyRefused", input.Key), nameof(inputs));
            }

            if (string.IsNullOrWhiteSpace(input.Value) || input.Value.Any(char.IsControl))
            {
                throw new ArgumentException(Strings.Format("GhInputValueRefused", input.Key), nameof(inputs));
            }

            return "--raw-field=" + input.Key + "=" + input.Value;
        })];
    }

    /// <summary>A workflow run with a tag input cuts a release, so it asks the person at High before it runs.</summary>
    public static bool GatesAtHigh(IReadOnlyList<string> args) => args.Any(a => a.StartsWith("--raw-field=tag=", StringComparison.Ordinal));

    // The --flag=value arguments for the fields that were given. At least one is needed, so an edit that changes nothing is refused.
    private static IReadOnlyList<string> Changes(params (string Prefix, string? Value)[] fields)
    {
        var given = fields.Where(f => !string.IsNullOrEmpty(f.Value)).Select(f => f.Prefix + Text(f.Value, f.Prefix.TrimStart('-').TrimEnd('='))).ToList();
        return given.Count > 0 ? given : throw new ArgumentException(Strings.Get("GhEditNeedsField"));
    }

    // A workflow or label name used as a positional argument: it must not look like a flag or a file reference.
    private static string Positional(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !char.IsLetterOrDigit(name[0]) || name.Any(char.IsControl))
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhNameRefused")), nameof(name));
        }

        return name;
    }

    private static string Tag(string? name)
    {
        if (name is null || !RefName.IsValid(name))
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhTargetRefused")), nameof(name));
        }

        return name;
    }

    private static string Color(string? color)
    {
        if (color is null || !System.Text.RegularExpressions.Regex.IsMatch(color, "^[0-9a-fA-F]{6}$"))
        {
            throw new ArgumentException(Strings.Get("GhColorRefused"), nameof(color));
        }

        return color;
    }

    // A comma-separated topic list, or null when none was given. Topics are lowercase letters, digits and hyphens.
    private static string? Topics(string? topics)
    {
        if (string.IsNullOrWhiteSpace(topics))
        {
            return null;
        }

        var parts = topics.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Any(p => !System.Text.RegularExpressions.Regex.IsMatch(p, "^[a-z0-9][a-z0-9-]{0,49}$")))
        {
            throw new ArgumentException(Strings.Get("GhTopicsRefused"), nameof(topics));
        }

        return string.Join(',', parts);
    }

    private static IReadOnlyList<string> Optional(string prefix, string? value) =>
        string.IsNullOrEmpty(value) ? [] : [prefix + Text(value, prefix.TrimStart('-').TrimEnd('='))];

    private static string Number(GhWriteRequest request)
    {
        if (request.Number is not { } number || number < 1)
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhNumberRefused")), nameof(request));
        }

        return number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Text(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('@'))
        {
            throw new ArgumentException(Strings.Format("GhWriteTextRefused", field), field);
        }

        return value;
    }

    private static string Ref(string? name)
    {
        if (name is not null && !RefName.IsValid(name))
        {
            throw new ArgumentException(Strings.Format("GhArgumentRefused", Strings.Get("GhTargetRefused")), nameof(name));
        }

        return name!;
    }

    private static string MethodFlag(string? method)
    {
        if (method is null || !MergeMethods.Contains(method))
        {
            throw new ArgumentException(Strings.Get("GhMethodRefused"), nameof(method));
        }

        return "--" + method;
    }

    private static string Sha(string? head)
    {
        if (head is null || !System.Text.RegularExpressions.Regex.IsMatch(head, "^[0-9a-f]{7,40}$"))
        {
            throw new ArgumentException(Strings.Get("GhShaRequired"), nameof(head));
        }

        return head;
    }
}

/// <summary>
/// Plans and confirms gh writes. A plan returns the exact command and a single-use token; nothing runs until ConfirmAsync. A token
/// expires after ten minutes. A merge pins the pull request's head commit at plan time, and confirm refuses when the base or head has moved.
/// </summary>
public sealed class GhWriteService(IGhRunner gh, Func<DateTime>? now = null, IRepoRulesSource? rules = null)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, GhPendingWrite> _pending = new();
    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);

    public async Task<GhPendingWrite> PlanAsync(string repoPath, GhWriteRequest request, CancellationToken ct = default)
    {
        var merge = request.Group == "pr" && request.Action == "merge";

        // Validate the request before any gh call. The placeholder head is only for this check; the real one is read below.
        _ = GhWriteCatalog.Build(request, merge ? "0000000" : null);

        var repo = await ResolveRepoAsync(repoPath, ct);
        string? baseRef = null;
        string? head = null;
        if (merge)
        {
            var view = await gh.RunAsync(repoPath, ["pr", "view", request.Number!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), "--json", "baseRefName,headRefOid", "--repo=" + repo], ct);
            (baseRef, head) = ReadPull(view);
            if (baseRef is null || head is null)
            {
                throw new ArgumentException(Strings.Format("GhViewFailed", view.Output.Trim()));
            }
        }

        var arguments = new List<string>(GhWriteCatalog.Build(request, head)) { "--repo=" + repo };
        var ruleKey = GhWriteCatalog.RuleKey(request.Group, request.Action);
        var ruleTarget = ruleKey is null ? null : GhWriteCatalog.RuleTarget(request, baseRef, rules?.For(repoPath)?.Rules.Committed.DefaultBranch);
        var overridden = ruleKey is not null && ruleTarget is not null && CheckRules(repoPath, ruleKey, ruleTarget);
        var pending = new GhPendingWrite(
            Token: Guid.NewGuid().ToString("N"),
            Action: request.Group + " " + request.Action,
            Number: request.Number,
            Repo: repo,
            RepoPath: repoPath,
            Arguments: arguments,
            Description: "gh " + string.Join(' ', arguments),
            Created: _now(),
            Base: baseRef,
            Head: head,
            RuleKey: ruleKey,
            RuleTarget: ruleTarget,
            Overridden: overridden);
        _pending[pending.Token] = pending;
        return pending;
    }

    // True when a rule refused the write and a waiver was used for it. Throws when a rule refuses and no waiver is left.
    private bool CheckRules(string repoPath, string ruleKey, string target)
    {
        if (rules?.For(repoPath) is { } source && !source.Rules.IsEmpty && RuleGuard.CheckGh(source.Rules, ruleKey, target) is { } refusal)
        {
            if (!RuleOverrides.TryConsume(source.Root, refusal.Action, refusal.Branch, DateTime.UtcNow))
            {
                var id = RuleOverrides.Request(source.Root, refusal.Action, refusal.Branch, DateTime.UtcNow);
                throw new RuleRefusedException(refusal.Message + " " + Strings.Format("RuleOverrideHint", source.Root, id));
            }

            return true;
        }

        return false;
    }

    public async Task<GitResult> ConfirmAsync(string token, CancellationToken ct = default)
    {
        if (!_pending.TryRemove(token, out var pending))
        {
            return new GitResult(false, -1, Strings.Get("GhTokenUnknown"));
        }

        if (_now() - pending.Created > Lifetime)
        {
            return new GitResult(false, -1, Strings.Get("GhTokenExpired"));
        }

        // A write waived at plan time is not checked again. Otherwise the rules may have changed since planning.
        if (!pending.Overridden && pending.RuleKey is not null && pending.RuleTarget is not null
            && rules?.For(pending.RepoPath) is { } source && !source.Rules.IsEmpty
            && RuleGuard.CheckGh(source.Rules, pending.RuleKey, pending.RuleTarget) is { } refusal)
        {
            return new GitResult(false, -1, refusal.Message);
        }

        if (pending.Base is not null)
        {
            var view = await gh.RunAsync(pending.RepoPath, ["pr", "view", pending.Number!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), "--json", "baseRefName,headRefOid", "--repo=" + pending.Repo], ct);
            var (baseRef, head) = ReadPull(view);
            if (baseRef is null)
            {
                return new GitResult(false, -1, Strings.Format("GhViewFailed", view.Output.Trim()));
            }

            if (baseRef != pending.Base)
            {
                return new GitResult(false, -1, Strings.Get("GhBaseMoved"));
            }

            if (head != pending.Head)
            {
                return new GitResult(false, -1, Strings.Get("GhHeadMoved"));
            }
        }

        return await gh.RunAsync(pending.RepoPath, pending.Arguments, ct);
    }

    /// <summary>True when this service holds the token of a planned gh write. The shared confirm uses it to route a token to gh.</summary>
    public bool Knows(string token) => _pending.ContainsKey(token);

    /// <summary>The exact gh command a planned token will run, or null for an unknown token. The approval prompt shows it.</summary>
    public string? Describe(string token) => _pending.TryGetValue(token, out var pending) ? pending.Description : null;

    /// <summary>True when a planned gh write is a delete (a release or a label). Confirm asks the person at High for these.</summary>
    public bool IsDestructive(string token) =>
        _pending.TryGetValue(token, out var pending) && (pending.Action.Split(' ') is [var group, "delete"] && group is "release" or "label"
            || pending.Action.Split(' ') is ["workflow", "run"] && GhWriteCatalog.GatesAtHigh(pending.Arguments));

    private async Task<string> ResolveRepoAsync(string repoPath, CancellationToken ct)
    {
        var result = await gh.RunAsync(repoPath, ["repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner"], ct);
        var name = result.Output.Trim();
        if (!result.Ok || name.Length == 0 || name.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(Strings.Format("GhRepoUnresolved", name));
        }

        return name;
    }

    // The base branch and head commit of a pull request from `gh pr view --json`; nulls when gh failed or the JSON is not what was asked for.
    private static (string? Base, string? Head) ReadPull(GitResult view)
    {
        if (!view.Ok)
        {
            return (null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse((view.Stdout ?? view.Output).Trim());
            return (doc.RootElement.GetProperty("baseRefName").GetString(), doc.RootElement.GetProperty("headRefOid").GetString());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, null);
        }
    }
}
