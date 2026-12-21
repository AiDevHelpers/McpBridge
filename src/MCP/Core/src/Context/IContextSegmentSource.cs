namespace AiDevHelpers.MCP.Core.Context;

/// <summary>
/// Supplies the context segments that build_adaptive_context plans from. The segment index (code indexing and
/// segmentation from AiDevHelpers) is ported later; until a source is registered, the tool reports that the index is unavailable.
/// </summary>
public interface IContextSegmentSource
{
    /// <summary>True when the segment index is available and a plan can be built.</summary>
    bool IsAvailable { get; }

    /// <summary>The segments to load for a prompt within the token budget, as readable lines.</summary>
    Task<IReadOnlyList<string>> PlanAsync(string prompt, int tokenBudget, CancellationToken ct);
}

/// <summary>The default until the segment index is ported: never available.</summary>
public sealed class UnavailableContextSegmentSource : IContextSegmentSource
{
    public bool IsAvailable => false;

    public Task<IReadOnlyList<string>> PlanAsync(string prompt, int tokenBudget, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}

