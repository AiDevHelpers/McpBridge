using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;

namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>
/// What to create. <paramref name="Template"/> is <c>sln</c> (a bare .slnx at <paramref name="Folder"/>, default the repo root) or a short
/// name from <c>dotnet new list --type solution</c> (created in <paramref name="Folder"/>, default the name).
/// </summary>
public sealed record SolutionRequest(string Root, string Name, string? Folder, string Template = "sln", string Format = "slnx");

/// <summary>The plan. <see cref="Token"/> is null when there are errors. <see cref="SolutionPath"/> is known only for the bare <c>sln</c> template.</summary>
public sealed record SolutionPlanResult(string? Token, string? SolutionPath, string? Folder, IReadOnlyList<string> Errors, IReadOnlyList<string> Notes);

public sealed record SolutionConfirmResult(bool Ok, string? Error, IReadOnlyList<string> Changed);

/// <summary>
/// Creates a new solution with <c>dotnet new</c>: the bare <c>sln --format slnx</c> template, or a template from the solution type
/// list. Plan writes nothing. Confirm re-checks the target, runs the template, and removes what it created when the template fails.
/// </summary>
public static class SolutionCreator
{
    private const string BareTemplate = "sln";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    private static readonly Regex NamePattern = new(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.CultureInvariant);
    private static readonly ConcurrentDictionary<string, Pending> Tokens = new();

    private sealed record Pending(SolutionRequest Request, string Folder, string? SolutionPath, DateTime Expires);

    public static async Task<SolutionPlanResult> PlanAsync(SolutionRequest request, RunCommand run, CancellationToken ct)
    {
        var plan = await BuildAsync(request, run, ct);
        if (plan.Errors.Count > 0 || plan.Folder is null)
        {
            return plan;
        }

        var token = Guid.NewGuid().ToString("N");
        Tokens[token] = new Pending(request, plan.Folder, plan.SolutionPath, DateTime.UtcNow + Lifetime);
        return plan with { Token = token };
    }

    public static async Task<SolutionConfirmResult> ConfirmAsync(string root, string token, RunCommand run, CancellationToken ct)
    {
        if (!Tokens.TryRemove(token, out var pending) || Path.GetFullPath(pending.Request.Root) != Path.GetFullPath(root))
        {
            return Fail(Strings.Get("FixTokenUnknown"));
        }

        if (DateTime.UtcNow > pending.Expires)
        {
            return Fail(Strings.Get("FixTokenExpired"));
        }

        var request = pending.Request;
        var again = await BuildAsync(request, run, ct);
        if (again.Errors.Count > 0)
        {
            return Fail(string.Join(" ", again.Errors));
        }

        var bare = IsBare(request.Template);
        var folderFull = Path.Combine(request.Root, pending.Folder.Replace('/', Path.DirectorySeparatorChar));
        var folderExisted = Directory.Exists(folderFull);
        try
        {
            Directory.CreateDirectory(folderFull);
            var arguments = bare
                ? new List<string> { "new", BareTemplate, "--format", request.Format.ToLowerInvariant(), "-n", request.Name, "-o", folderFull }
                : ["new", request.Template, "-n", request.Name, "-o", folderFull];
            var created = await run(new CommandRequest
            {
                FileName = "dotnet",
                Arguments = arguments,
                WorkingDirectory = request.Root,
                Timeout = TimeSpan.FromMinutes(5),
            }, ct);
            var files = bare
                ? [pending.SolutionPath!]
                : Directory.EnumerateFiles(folderFull, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(request.Root, f).Replace('\\', '/'))
                    .Order(StringComparer.Ordinal)
                    .ToList();
            var madeSolution = bare
                ? File.Exists(Path.Combine(request.Root, pending.SolutionPath!.Replace('/', Path.DirectorySeparatorChar)))
                : files.Any(f => f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase));
            if (!created.Success || !madeSolution)
            {
                Rollback(request.Root, folderFull, folderExisted, bare ? Path.Combine(request.Root, pending.SolutionPath!.Replace('/', Path.DirectorySeparatorChar)) : null);
                var detail = created.StdErr.Length > 0 ? created.StdErr : created.StdOut;
                return Fail(Strings.Format("SolutionNewFailed", detail.Length <= 2000 ? detail : detail[^2000..]));
            }

            return new SolutionConfirmResult(true, null, files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Rollback(request.Root, folderFull, folderExisted, bare ? Path.Combine(request.Root, pending.SolutionPath!.Replace('/', Path.DirectorySeparatorChar)) : null);
            return Fail(Strings.Format("SolutionNewFailed", ex.Message));
        }
    }

    private static bool IsBare(string template) => string.Equals(template, BareTemplate, StringComparison.OrdinalIgnoreCase);

    private static SolutionPlanResult Refused(List<string> errors) => new(null, null, null, errors, []);

    private static async Task<SolutionPlanResult> BuildAsync(SolutionRequest request, RunCommand run, CancellationToken ct)
    {
        var errors = new List<string>();
        var bare = IsBare(request.Template);
        if (string.IsNullOrEmpty(request.Name) || !NamePattern.IsMatch(request.Name))
        {
            errors.Add(Strings.Get("AddInvalidName"));
        }

        var isSln = string.Equals(request.Format, "sln", StringComparison.OrdinalIgnoreCase);
        if (!isSln && !string.Equals(request.Format, "slnx", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(Strings.Format("SolutionNewFormat", request.Format));
        }

        var folder = string.IsNullOrWhiteSpace(request.Folder)
            ? (bare ? string.Empty : request.Name)
            : ElevationFiles.Normalize(request.Folder).TrimEnd('/');
        if (folder.Length > 0 && !ElevationFiles.IsSafePath(folder))
        {
            errors.Add(Strings.Format("AddFolderUnsafe", folder));
        }

        if (errors.Count > 0)
        {
            return Refused(errors);
        }

        if (bare)
        {
            var ext = isSln ? "sln" : "slnx";
            var path = folder.Length == 0 ? $"{request.Name}.{ext}" : $"{folder}/{request.Name}.{ext}";
            if (File.Exists(Path.Combine(request.Root, path.Replace('/', Path.DirectorySeparatorChar))))
            {
                errors.Add(Strings.Format("SolutionNewExists", path));
            }

            return new SolutionPlanResult(null, path, errors.Count == 0 ? folder : null, errors, []);
        }

        if (folder.Length == 0)
        {
            return Refused([Strings.Get("SolutionNewTemplateFolder")]);
        }

        var folderFull = Path.Combine(request.Root, folder.Replace('/', Path.DirectorySeparatorChar));
        if (Directory.Exists(folderFull) && Directory.EnumerateFileSystemEntries(folderFull).Any())
        {
            errors.Add(Strings.Format("AddFolderNotEmpty", folder));
        }

        var listed = await run(new CommandRequest
        {
            FileName = "dotnet",
            Arguments = ["new", "list", "--type", "solution"],
            Timeout = TimeSpan.FromMinutes(2),
        }, ct);
        var templates = listed.Success ? TemplateList.Parse(listed.StdOut) : new TemplateListResult(false, [], listed.StdErr);
        if (!templates.Ok || !templates.Items.Any(t => string.Equals(t.ShortName, request.Template, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(Strings.Format("AddTemplateUnknown", request.Template));
        }

        return new SolutionPlanResult(null, null, errors.Count == 0 ? folder : null, errors, [Strings.Get("SolutionNewTemplateNote")]);
    }

    /// <summary>
    /// Undoes a failed create. A bare run owns only <paramref name="file"/>; a template run owns the whole folder (the plan required it
    /// empty or absent). Parent folders this confirm created are removed when empty; the repo root never is.
    /// </summary>
    private static void Rollback(string root, string folder, bool folderExisted, string? file)
    {
        if (file is not null)
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
        else if (Directory.Exists(folder))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder).ToList())
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
        }

        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var current = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        while (!folderExisted && current.Length > rootFull.Length && Directory.Exists(current) && !Directory.EnumerateFileSystemEntries(current).Any())
        {
            Directory.Delete(current);
            current = Path.GetDirectoryName(current) ?? rootFull;
        }
    }

    private static SolutionConfirmResult Fail(string error) => new(false, error, []);
}
