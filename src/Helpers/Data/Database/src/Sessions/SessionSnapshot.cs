namespace AiDevHelpers.Data.Database;

/// <summary>A named, saved working context for one root. The payload is the caller's text, stored as is.</summary>
public sealed class SessionSnapshot
{
    public long Id { get; set; }

    public string Root { get; set; } = "";

    public string Name { get; set; } = "";

    public DateTime CreatedUtc { get; set; }

    public string Payload { get; set; } = "";
}

