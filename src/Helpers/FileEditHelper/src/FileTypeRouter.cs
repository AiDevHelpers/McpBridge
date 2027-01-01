namespace AiDevHelpers.Helpers.FileEditHelper;

/// <summary>The planned result of a text edit: the full new text of the file, or an error. The engine writes it.</summary>
public sealed record FilePlan(string? NewContent, int LinesChanged, string? Error);

/// <summary>
/// A per-file-type edit helper. A helper claims the edits it can run and plans the new file text. It never writes: the engine does
/// the dry run, the backup and the atomic write.
/// </summary>
public interface IFileTypeHelper
{
    /// <summary>File extensions this helper serves, such as ".md" or ".d.ts". Matched as a file-name suffix, case-insensitively.</summary>
    IReadOnlyCollection<string> Extensions { get; }

    /// <summary>True when this helper runs the operation. Anything it returns false for falls back to the text editor.</summary>
    bool CanHandle(EditOperation op);

    /// <summary>Plans the new text of the file. <paramref name="content" /> is the decoded file text.</summary>
    Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct);
}

/// <summary>Holds the registered <see cref="IFileTypeHelper" />s by extension and finds the one that claims an operation.</summary>
public sealed class FileTypeRouter
{
    private readonly Dictionary<string, IFileTypeHelper> _byExtension = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a helper for each of its extensions. A duplicate extension, or a .NET extension, throws.</summary>
    public void Register(IFileTypeHelper helper)
    {
        ArgumentNullException.ThrowIfNull(helper);
        foreach (var ext in helper.Extensions)
        {
            if (FileEditPlanner.RequiresIde("x" + ext))
                throw new InvalidOperationException(Strings.Format("FileTypeDotNet", ext));

            if (!_byExtension.TryAdd(ext, helper))
                throw new InvalidOperationException(Strings.Format("FileTypeDuplicate", ext));
        }
    }

    /// <summary>The helper for this file that claims the operation, or null. The longest matching extension wins.</summary>
    public IFileTypeHelper? Find(string filePath, EditOperation op)
    {
        var name = Path.GetFileName(filePath);
        IFileTypeHelper? best = null;
        var bestLength = -1;
        foreach (var (ext, helper) in _byExtension)
        {
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && ext.Length > bestLength)
            {
                best = helper;
                bestLength = ext.Length;
            }
        }

        return best is not null && best.CanHandle(op) ? best : null;
    }
}
