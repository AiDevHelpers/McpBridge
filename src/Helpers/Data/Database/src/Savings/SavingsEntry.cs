namespace AiDevHelpers.Data.Database;

/// <summary>One recorded token saving for a root, from one tool call.</summary>
public sealed class SavingsEntry
{
    public long Id { get; set; }

    public string Root { get; set; } = "";

    public string Tool { get; set; } = "";

    public long TokensSaved { get; set; }

    public DateTime RecordedUtc { get; set; }
}

