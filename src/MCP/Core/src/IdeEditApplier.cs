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

        var edit = EditFor(op);
        if (edit is null)
        {
            return new EditResult(false, Strings.Get("IdeEditRegexUnsupported"), op.FilePath);
        }

        var args = new Dictionary<string, object?>
        {
            ["root"] = root,
            ["file"] = target.FullPath,
            ["edits"] = new List<IDictionary<string, object?>> { edit },
            ["confirm"] = true,
        };

        var reply = await IdeInstanceRouter.CallAsync("replaceInFile", args, solutionPath, ct, "VisualStudio");
        return Interpret(reply, target.FullPath);
    }

    /// <summary>The bridge's edit for one operation. Null for a regex delete, which the bridge cannot express.</summary>
    private static Dictionary<string, object?>? EditFor(EditOperation op) => op switch
    {
        ReplaceOperation r => Edit(r.OldText, r.NewText, r.Occurrence),
        InsertOperation i => Edit(i.Anchor, i.After ? i.Anchor + i.Content : i.Content + i.Anchor, 1),
        DeleteOperation d when !d.IsRegex => Edit(d.Pattern, string.Empty, 0),
        _ => null,
    };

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
