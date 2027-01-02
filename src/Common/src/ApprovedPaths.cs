namespace AiDevHelpers.Common;

/// <summary>
/// Folders the person approved for the call in progress. A yes on the tray for a path outside our roots lets that call reach the
/// approved folder (and nothing else). Scoped to one call's async flow: the scope ends when the call does.
/// </summary>
public static class ApprovedPaths
{
    private static readonly AsyncLocal<string[]?> Current = new();

    /// <summary>The approved folders for this call, or none.</summary>
    public static IReadOnlyList<string> Roots => Current.Value ?? [];

    /// <summary>Starts a scope for one call. Disposing it ends the approvals made inside it.</summary>
    public static IDisposable Scope()
    {
        var previous = Current.Value;
        return new Restore(() => Current.Value = previous);
    }

    /// <summary>Approves these folders for the current scope.</summary>
    public static void Add(IEnumerable<string> folders)
    {
        var list = Current.Value?.ToList() ?? [];
        list.AddRange(folders.Where(f => !string.IsNullOrWhiteSpace(f)));
        Current.Value = list.ToArray();
    }

    private sealed class Restore(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
