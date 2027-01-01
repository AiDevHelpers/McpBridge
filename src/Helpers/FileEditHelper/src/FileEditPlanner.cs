namespace AiDevHelpers.Helpers.FileEditHelper;

using AiDevHelpers.Common;

/// <summary>Validates a text edit with a dry run, then applies it in one call. Nothing is written when the dry run fails.</summary>
public sealed class FileEditPlanner(FileEditEngine engine, IIdeEditRouter? router = null, IIdeEditApplier? applier = null, FileTypeRouter? types = null)
{
    /// <summary>File types that must go through the IDE edit path. Other files keep the direct text path.</summary>
    private static readonly string[] DotNetExtensions = [".cs", ".vb", ".fs", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".sln", ".slnx", ".resx", ".xaml"];

    /// <summary>True when the file is a .NET file whose edit must route through an IDE.</summary>
    public static bool RequiresIde(string filePath) =>
        DotNetExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a plan may proceed for this file, and the IDE state to report. A .NET file needs one open IDE, or a known solution
    /// whose preferred IDE starts at confirm. Ambiguous and unknown routes are refused. Text files need no route.
    /// </summary>
    private bool RouteAllows(string filePath, string root, out string ideState)
    {
        ideState = string.Empty;
        if (!RequiresIde(filePath) || router is null)
            return true;

        var route = router.Resolve(root);
        if (route.Status == IdeRouteStatus.Ok)
        {
            ideState = Strings.Format("PlanIdeOpen", route.SolutionPath);
            return true;
        }

        if (route.Status == IdeRouteStatus.NoInstance && route.SolutionPath is not null)
        {
            ideState = Strings.Format("PlanIdeLaunchAtConfirm", route.SolutionPath);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Validates an edit and applies it in one call. The route and path are checked, then a dry run validates the edit against the
    /// current file. A failed dry run writes nothing and returns its error. A .NET file is applied through the IDE.
    /// </summary>
    public async Task<EditResult> ApplyAsync(EditOperation op, string root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root))
            return new EditResult(false, Strings.Get("NoWorkspaceRoot"), op.FilePath);

        if (!RouteAllows(op.FilePath, root, out _))
            return new EditResult(false, Strings.Get("PlanNoIdeRoute"), op.FilePath);

        var target = WorkspacePathGuard.Resolve(op.FilePath, root);
        if (!target.Ok)
            return new EditResult(false, target.Error, op.FilePath);

        if (!File.Exists(target.FullPath))
            return new EditResult(false, Strings.Format("FileNotFound", op.FilePath), op.FilePath);

        // A text file that a registered helper claims is planned by that helper. A .NET file never is.
        IFileTypeHelper? helper;
        try
        {
            helper = RequiresIde(op.FilePath) ? null : types?.Find(op.FilePath, op);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new EditResult(false, Strings.Format("HelperFailed", ex.Message), op.FilePath);
        }

        if (helper is not null)
            return await engine.ApplyPlannedAsync(op, root, helper, ct);

        var check = await engine.ApplyAsync(op with { DryRun = true }, root, ct);
        if (!check.Ok || op.DryRun)
            return check;

        if (router is not null && RequiresIde(op.FilePath))
            return await ApplyThroughIdeAsync(op, root, ct);

        return await engine.ApplyAsync(op, root, ct);
    }


    /// <summary>
    /// Creates a new file. A .NET file is created through the IDE: its source is written and added to the owning project, or a new
    /// solution is made. A text file is written directly. An existing file is refused, so create never overwrites.
    /// </summary>
    public async Task<EditResult> CreateAsync(string filePath, string content, string root, bool dryRun, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root))
            return new EditResult(false, Strings.Get("NoWorkspaceRoot"), filePath);

        var target = WorkspacePathGuard.Resolve(filePath, root);
        if (!target.Ok)
            return new EditResult(false, target.Error, filePath);

        if (File.Exists(target.FullPath))
            return new EditResult(false, Strings.Format("CreateExists", filePath), filePath);

        var lines = content.Length == 0 ? 0 : content.Split('\n').Length;
        if (!RequiresIde(filePath))
        {
            // A registered helper may plan the new file's text; it never writes the file itself.
            var text = content;
            var helper = types?.FindByPath(filePath);
            bool claimed;
            try
            {
                claimed = helper is not null && helper.CanCreate(filePath);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new EditResult(false, Strings.Format("HelperFailed", ex.Message), filePath);
            }

            if (claimed)
            {
                FilePlan plan;
                try
                {
                    plan = helper!.PlanCreate(filePath, content);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return new EditResult(false, Strings.Format("HelperFailed", ex.Message), filePath);
                }

                if (plan.Error is not null || plan.NewContent is null)
                    return new EditResult(false, plan.Error ?? string.Empty, filePath);

                text = plan.NewContent;
                lines = plan.LinesChanged;
            }

            if (!dryRun)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target.FullPath)!);
                try
                {
                    // CreateNew: a file that appeared after the check above is refused, never overwritten.
                    await using var stream = new FileStream(target.FullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
                    await stream.WriteAsync(new System.Text.UTF8Encoding(false).GetBytes(text), ct);
                }
                catch (IOException ex)
                {
                    return new EditResult(false, Strings.Format("WriteFailed", ex.Message), filePath);
                }
            }

            return new EditResult(true, null, filePath, lines, dryRun);
        }

        if (router is null || !RouteAllows(filePath, root, out _))
            return new EditResult(false, Strings.Get("CreateNoRoute"), filePath);

        if (dryRun)
            return new EditResult(true, null, filePath, lines, true);

        if (applier is null)
            return new EditResult(false, Strings.Get("PlanNoIdeApplier"), filePath);

        var route = router.Resolve(root);
        if (route.Status == IdeRouteStatus.NoInstance && route.SolutionPath is { } solution)
        {
            var launchError = await applier.LaunchAsync(solution, ct);
            if (launchError is not null)
                return new EditResult(false, launchError, filePath);

            route = router.Resolve(root);
        }

        if (route.Status != IdeRouteStatus.Ok || route.SolutionPath is null)
            return new EditResult(false, Strings.Get("PlanNoIdeRoute"), filePath);

        return await applier.CreateAsync(filePath, content, root, route.SolutionPath, ct);
    }

    /// <summary>
    /// Applies a .NET edit through the IDE, never on the disk. A closed IDE is launched here, only when the edit needs it. Rename and
    /// regex delete are not routed to the IDE yet and are refused before any launch.
    /// </summary>
    private async Task<EditResult> ApplyThroughIdeAsync(EditOperation op, string root, CancellationToken ct)
    {
        if (applier is null)
            return new EditResult(false, Strings.Get("PlanNoIdeApplier"), op.FilePath);

        if (!IdeRouted(op))
            return new EditResult(false, Strings.Format("PlanIdeKindUnsupported", KindName(op)), op.FilePath);

        var before = await Sha256OfAsync(op.FilePath, root, ct);
        var route = router!.Resolve(root);
        if (route.Status == IdeRouteStatus.NoInstance && route.SolutionPath is { } solution)
        {
            var launchError = await applier.LaunchAsync(solution, ct);
            if (launchError is not null)
                return new EditResult(false, launchError, op.FilePath);

            route = router.Resolve(root);
        }

        if (route.Status != IdeRouteStatus.Ok || route.SolutionPath is null)
            return new EditResult(false, Strings.Get("PlanNoIdeRoute"), op.FilePath);

        var outcome = await applier.ApplyAsync(op with { DryRun = false }, root, route.SolutionPath, ct);
        if (outcome.Ok || await Sha256OfAsync(op.FilePath, root, ct) == before)
            return outcome;

        // The IDE failed but the file changed on disk: the write may have landed, so say the outcome is unknown.
        return new EditResult(false, Strings.Format("IdeOutcomeUnknown", outcome.Error ?? string.Empty), op.FilePath);
    }

    /// <summary>True when the operation can run through the IDE. Rename and regex delete are not routed yet.</summary>
    private static bool IdeRouted(EditOperation op) => op switch
    {
        ReplaceOperation or InsertOperation => true,
        DeleteOperation d => !d.IsRegex,
        EditBatchOperation b => b.Edits.All(e => e is not EditBatchOperation && IdeRouted(e)),
        _ => false,
    };

    private static string KindName(EditOperation op) => op switch
    {
        ReplaceOperation => "replace",
        InsertOperation => "insert",
        DeleteOperation => "delete",
        RenameOperation => "rename",
        EditBatchOperation => "batch",
        _ => op.GetType().Name,
    };

    /// <summary>The SHA-256 of a file's bytes, or an empty string when the path does not resolve. Used to detect a write.</summary>
    private static async Task<string> Sha256OfAsync(string filePath, string root, CancellationToken ct)
    {
        var target = WorkspacePathGuard.Resolve(filePath, root);
        return !target.Ok || !File.Exists(target.FullPath)
            ? string.Empty
            : Sha256Hex.OfBytes(await File.ReadAllBytesAsync(target.FullPath, ct));
    }
}
