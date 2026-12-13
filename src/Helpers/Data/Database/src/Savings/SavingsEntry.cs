namespace AiDevHelpers.Data.Database;

/// <summary>One recorded token saving for a root, from one tool call.</summary>
public sealed class SavingsEntry
{
    public long Id { get; set; }

    public string Root { get; set; } = "";

    public string Tool { get; set; } = "";

    /// <summary>Tokens before distillation, from the estimator.</summary>
    public long RawTokens { get; set; }

    /// <summary>Tokens after distillation (the summary that was stored or returned).</summary>
    public long DistilledTokens { get; set; }

    /// <summary>RawTokens minus DistilledTokens; can be negative when distillation grew the text.</summary>
    public long TokensSaved { get; set; }

    /// <summary>Wall time of the call that produced the saving.</summary>
    public int DurationMs { get; set; }

    public DateTime RecordedUtc { get; set; }
}

