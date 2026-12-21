namespace AiDevHelpers.Helpers.FileEditHelper;

/// <summary>
/// Several edits to one file. They apply in order to an in-memory copy and the file is written once: if any edit fails,
/// nothing is written. Newlines in the edits follow the file's own line endings.
/// </summary>
public sealed record EditBatchOperation(string FilePath, IReadOnlyList<EditOperation> Edits, string? Description = null, bool DryRun = false)
    : EditOperation(FilePath, Description, DryRun);
