using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.IdeHelpers.Core;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Applies a .NET edit through the bridge's replaceInFile action and launches the preferred Visual Studio when none is open.
/// A file with unsaved changes in the IDE is refused by the bridge and reported here, never written.
/// </summary>
public sealed class IdeEditApplier(IIdeBridge bridge) : IIdeEditApplier
{
    public async Task<string?> LaunchAsync(string solutionPath, CancellationToken ct)
    {
        if (string.Equals(RepoConfig.PreferredIde(solutionPath), "VsCode", StringComparison.OrdinalIgnoreCase))
        {
            return Strings.Get("IdeVsCodeLaunchUnsupported");
        }

        AiDevHelpers.Common.IdeDiagnosticLog.Record("launch", $"requested solution={solutionPath}");
        var reply = await IdeInstanceLifecycle.LaunchAsync(bridge, solutionPath, ct);
        AiDevHelpers.Common.IdeDiagnosticLog.Record("launch", $"reply solution={solutionPath} {reply}");
        using var doc = JsonDocument.Parse(reply);
        if (Flag(doc.RootElement, "ok"))
        {
            return null;
        }

        return Text(doc.RootElement, "error") ?? Strings.Get("IdeEditNoReply");
    }

    public async Task<EditResult> ApplyAsync(EditOperation op, string root, string solutionPath, CancellationToken ct)
    {
        var target = AiDevHelpers.Common.WorkspacePathGuard.Resolve(op.FilePath, root);
        if (!target.Ok)
        {
            return new EditResult(false, target.Error, op.FilePath);
        }

        var edits = EditsFor(op);
        if (edits is null)
        {
            return new EditResult(false, Strings.Get("IdeEditRegexUnsupported"), op.FilePath);
        }

        var args = new Dictionary<string, object?>
        {
            ["root"] = root,
            ["file"] = target.FullPath,
            ["edits"] = edits,
            ["confirm"] = true,
        };

        var reply = await bridge.CallRawAsync("replaceInFile", args, solutionPath, ct, "VisualStudio");
        var result = Unanswered(Interpret(reply, target.FullPath), op.FilePath);
        AiDevHelpers.Common.IdeDiagnosticLog.Record("edit",
            $"apply file={target.FullPath} solution={solutionPath} ok={result.Ok} error={result.Error}");
        if (!result.Ok || !target.FullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return result;
        }

        // Report only: the edit stands whatever the build says.
        return result with { Description = await CompileReportAsync(solutionPath, ct) };
    }

    /// <summary>The bridge's edits for one operation or a batch. Null when one of them is a regex delete, which the bridge cannot express.</summary>
    private static List<IDictionary<string, object?>>? EditsFor(EditOperation op)
    {
        IReadOnlyList<EditOperation> ops = op is EditBatchOperation batch ? batch.Edits : new List<EditOperation> { op };
        var edits = new List<IDictionary<string, object?>>();
        foreach (var item in ops)
        {
            var edit = EditFor(item);
            if (edit is null)
            {
                return null;
            }

            edits.Add(edit);
        }

        return edits;
    }

    private static Dictionary<string, object?>? EditFor(EditOperation op) => op switch
    {
        ReplaceOperation r => Edit(r.OldText, r.NewText, r.Occurrence),
        // An insert goes as an insert: the bridge adds the content beside the anchor and never rewrites the anchor's bytes.
        InsertOperation i => Insert(i.Anchor, i.Content, i.After ? "after" : "before"),
        DeleteOperation d when !d.IsRegex => Edit(d.Pattern, string.Empty, 0),
        _ => null,
    };

    private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj"];
    private static readonly string[] SolutionExtensions = [".sln", ".slnx"];

    /// <summary>
    /// Creates a new file through the IDE. A solution is made by the IDE. A source file is written and added to its owning project as
    /// an existing file, so the IDE links the file it already has. A project file is refused: the bridge adds items, not projects.
    /// </summary>
    public async Task<EditResult> CreateAsync(string filePath, string content, string root, string solutionPath, CancellationToken ct)
    {
        var target = AiDevHelpers.Common.WorkspacePathGuard.Resolve(filePath, root);
        if (!target.Ok)
        {
            return new EditResult(false, target.Error, filePath);
        }

        var extension = Path.GetExtension(target.FullPath);
        if (ProjectExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return new EditResult(false, Strings.Get("CreateProjectRefused"), filePath);
        }

        if (SolutionExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            if (content.Length > 0)
            {
                return new EditResult(false, Strings.Get("CreateSolutionContent"), filePath);
            }

            var solutionReply = await bridge.CallRawAsync("newSolution", new Dictionary<string, object?> { ["solutionPath"] = target.FullPath }, solutionPath, ct, "VisualStudio");
            return Acknowledged(solutionReply, filePath);
        }

        var project = OwningProjectName(target.FullPath, root);
        if (project is null)
        {
            return new EditResult(false, Strings.Format("CreateNoProject", filePath), filePath);
        }

        // Written first, then added to the project as an existing file. A failed add removes the file so none is left unlisted.
        Directory.CreateDirectory(Path.GetDirectoryName(target.FullPath)!);
        await File.WriteAllTextAsync(target.FullPath, content, new System.Text.UTF8Encoding(false), ct);
        var reply = await bridge.CallRawAsync(
            "addProjectItem",
            new Dictionary<string, object?> { ["project"] = project, ["file"] = target.FullPath, ["mode"] = "fromFile", ["confirm"] = true },
            solutionPath,
            ct,
            "VisualStudio");
        var result = Acknowledged(reply, filePath);
        if (result.Ok)
        {
            return result;
        }

        File.Delete(target.FullPath);
        return new EditResult(false, Strings.Format("CreateRemoved", result.Error ?? string.Empty), filePath);
    }

    /// <summary>The bridge's ok or error for a call that changes the IDE and writes nothing else.</summary>
    private static EditResult Acknowledged(string reply, string filePath)
    {
        using var doc = JsonDocument.Parse(reply);
        return Flag(doc.RootElement, "ok")
            ? new EditResult(true, null, filePath)
            : Unanswered(new EditResult(false, Text(doc.RootElement, "error") ?? Strings.Get("IdeEditNoReply"), filePath), filePath);
    }

    /// <summary>
    /// When the IDE did not answer, the error says so, that nothing was written, and what to do next. Other errors pass through unchanged.
    /// </summary>
    internal static EditResult Unanswered(EditResult result, string filePath)
    {
        if (result.Ok || result.Error is null)
        {
            return result;
        }

        var notAnswering = result.Error.Contains("Could not reach", StringComparison.OrdinalIgnoreCase)
            || result.Error.Contains("did not accept", StringComparison.OrdinalIgnoreCase)
            || result.Error.Contains("no usable reply", StringComparison.OrdinalIgnoreCase)
            || result.Error.Contains("timed out", StringComparison.OrdinalIgnoreCase);
        return notAnswering
            ? new EditResult(false, Strings.Format("IdeEditNotAnswering", result.Error), filePath)
            : result;
    }

    /// <summary>The name of the one project file in the nearest folder above the new file that has one, searched up to the root.</summary>
    private static string? OwningProjectName(string fullPath, string root)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd('\\', '/');
        for (var dir = Path.GetDirectoryName(fullPath); dir is not null && dir.Length >= rootFull.Length; dir = Path.GetDirectoryName(dir))
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            var projects = ProjectExtensions.SelectMany(ext => Directory.GetFiles(dir, "*" + ext)).ToArray();
            if (projects.Length == 1)
            {
                return Path.GetFileNameWithoutExtension(projects[0]);
            }

            if (projects.Length > 1)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Builds the IDE's build and error list after a .cs edit. A build that does not finish is reported, not raised.</summary>
    private async Task<string> CompileReportAsync(string solutionPath, CancellationToken ct)
    {
        var build = await bridge.CallRawAsync("build", new Dictionary<string, object?>(), solutionPath, ct, "VisualStudio");
        using (var buildDoc = JsonDocument.Parse(build))
        {
            if (!Flag(buildDoc.RootElement, "ok"))
            {
                return Strings.Get("IdeCompileNotRun");
            }
        }

        var diagnostics = await bridge.CallRawAsync("getBuildDiagnostics", new Dictionary<string, object?> { ["severity"] = "error" }, solutionPath, ct, "VisualStudio");
        return CompileSummary(diagnostics);
    }

    /// <summary>Describes a getBuildDiagnostics reply: no errors, the count with the first message, or that the check did not run.</summary>
    public static string CompileSummary(string reply)
    {
        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        if (!Flag(root, "ok") || !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
        {
            return Strings.Get("IdeCompileNotRun");
        }

        var count = Number(result, "count");
        if (count == 0)
        {
            return Strings.Get("IdeCompileClean");
        }

        var first = result.TryGetProperty("diagnostics", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0
            ? Text(list[0], "message") ?? string.Empty
            : string.Empty;
        return Strings.Format("IdeCompileErrors", count, first);
    }

    private static Dictionary<string, object?> Edit(string oldText, string newText, int occurrence) => new()
    {
        ["oldText"] = oldText,
        ["newText"] = newText,
        ["occurrence"] = occurrence,
    };

    private static Dictionary<string, object?> Insert(string anchor, string content, string position) => new()
    {
        ["oldText"] = anchor,
        ["newText"] = content,
        ["occurrence"] = 1,
        ["insert"] = position,
    };

    /// <summary>Reads the router's reply for a replaceInFile call. Refuses when the IDE skipped the file or could not write it.</summary>
    public static EditResult Interpret(string reply, string filePath)
    {
        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        if (!Flag(root, "ok"))
        {
            return new EditResult(false, Text(root, "error") ?? Strings.Get("IdeEditNoReply"), filePath);
        }

        if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
        {
            return new EditResult(false, Strings.Get("IdeEditNoReply"), filePath);
        }

        if (result.TryGetProperty("failed", out var failed) && failed.ValueKind == JsonValueKind.Array && failed.GetArrayLength() > 0)
        {
            return new EditResult(false, Strings.Format("IdeEditFailed", Text(failed[0], "error") ?? filePath), filePath);
        }

        // The single-file replaceInFile reply: planned=false with the changed line count and no applied object.
        if (!result.TryGetProperty("applied", out _) && result.TryGetProperty("planned", out var planned) && planned.ValueKind == JsonValueKind.False)
        {
            return new EditResult(true, null, filePath, Number(result, "linesChanged"));
        }

        if (!result.TryGetProperty("applied", out var applied) || applied.ValueKind != JsonValueKind.Object)
        {
            return new EditResult(false, Strings.Get("IdeEditNoReply"), filePath);
        }

        if (applied.TryGetProperty("skipped", out var skipped) && skipped.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in skipped.EnumerateArray())
            {
                if (PathCompare.Same(Text(entry, "file"), filePath))
                {
                    return new EditResult(false, Strings.Format("IdeEditSkipped", Text(entry, "reason") ?? string.Empty), filePath);
                }
            }
        }

        var lines = 0;
        if (applied.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in files.EnumerateArray())
            {
                lines += Number(entry, "matches");
            }
        }

        return new EditResult(true, null, filePath, lines);
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
}
