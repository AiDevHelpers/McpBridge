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

    /// <summary>True when this helper plans the creation of a new file at this path. Default: no, so create stays on the text path.</summary>
    bool CanCreate(string filePath) => false;

    /// <summary>Plans the text of a new file from the caller's content. Called only when <see cref="CanCreate" /> is true.</summary>
    FilePlan PlanCreate(string filePath, string content) => throw new NotSupportedException();

    /// <summary>
    /// Serves a read of a file this helper owns (file_read). <paramref name="fullPath" /> has already passed the path guard. Null, the default,
    /// means not claimed: the text reader reads the file.
    /// </summary>
    FileReadResult? TryRead(string fullPath, int? startLine, int? endLine) => null;
}

/// <summary>Holds the registered <see cref="IFileTypeHelper" />s by extension and finds the one that claims an operation.</summary>
public sealed class FileTypeRouter
{
    private readonly Dictionary<string, IFileTypeHelper> _byExtension = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a helper for each of its extensions. A duplicate extension, or a .NET extension, throws.</summary>
    public void Register(IFileTypeHelper helper)
    {
        ArgumentNullException.ThrowIfNull(helper);
        // Validate every extension before adding any, so a failed registration leaves nothing behind.
        foreach (var ext in helper.Extensions)
        {
            if (ext.Length < 2 || ext[0] != '.')
                throw new ArgumentException(Strings.Format("FileTypeExtensionForm", ext), nameof(helper));

            if (FileEditPlanner.RequiresIde("x" + ext))
                throw new InvalidOperationException(Strings.Format("FileTypeDotNet", ext));

            if (_byExtension.ContainsKey(ext))
                throw new InvalidOperationException(Strings.Format("FileTypeDuplicate", ext));
        }

        foreach (var ext in helper.Extensions)
            _byExtension[ext] = helper;
    }

    /// <summary>The helper for this file's extension, without asking whether it claims anything. The longest matching extension wins.</summary>
    public IFileTypeHelper? FindByPath(string filePath)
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

        return best;
    }

    /// <summary>The read served by the helper for this file's extension, or null when no helper claims the read (the text reader serves it).</summary>
    public FileReadResult? Read(string fullPath, int? startLine, int? endLine) =>
        FindByPath(fullPath)?.TryRead(fullPath, startLine, endLine);

    /// <summary>The helper for this file that claims the operation, or null.</summary>
    public IFileTypeHelper? Find(string filePath, EditOperation op)
    {
        var best = FindByPath(filePath);
        return best is not null && best.CanHandle(op) ? best : null;
    }
}
