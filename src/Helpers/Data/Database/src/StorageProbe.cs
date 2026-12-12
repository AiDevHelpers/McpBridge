namespace AiDevHelpers.Data.Database;

/// <summary>DB-2 probe entity that exercises the unit of work. Removed once DB-5 adds real entities.</summary>
public sealed class StorageProbe
{
    public long Id { get; set; }

    public string Value { get; set; } = "";
}

