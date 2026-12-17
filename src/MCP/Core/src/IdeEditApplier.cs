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
public sealed class IdeEditApplier : IIdeEditApplier
{
    public async Task<string?> LaunchAsync(string solutionPath, CancellationToken ct)
    {
        if (string.Equals(RepoConfig.PreferredIde(solutionPath), "VsCode", StringComparison.OrdinalIgnoreCase))
        {
            return Strings.Get("IdeVsCodeLaunchUnsupported");
        }

        var reply = await IdeInstanceLifecycle.LaunchAsync(solutionPath, ct);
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

        var reply = await IdeInstanceRouter.CallAsync("replaceInFile", args, solutionPath, ct, "VisualStudio");
        var result = Interpret(reply, target.FullPath);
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
        InsertOperation i => Edit(i.Anchor, i.After ? i.Anchor + i.Content : i.Content + i.Anchor, 1),
        DeleteOperation d when !d.IsRegex => Edit(d.Pattern, string.Empty, 0),
        _ => null,
    };

    /// <summary>Builds the IDE's build and error list after a .cs edit. A build that does not finish is reported, not raised.</summary>
    private static async Task<string> CompileReportAsync(string solutionPath, CancellationToken ct)
    {
        var build = await IdeInstanceRouter.CallAsync("build", new Dictionary<string, object?>(), solutionPath, ct, "VisualStudio");
        using (var buildDoc = JsonDocument.Parse(build))
        {
            if (!Flag(buildDoc.RootElement, "ok"))
            {
                return Strings.Get("IdeCompileNotRun");
            }
        }

        var diagnostics = await IdeInstanceRouter.CallAsync("getBuildDiagnostics", new Dictionary<string, object?> { ["severity"] = "error" }, solutionPath, ct, "VisualStudio");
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
