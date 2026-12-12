namespace AiDevHelpers.Data.Database;

/// <summary>One embedded span of a source file in a root's semantic index.</summary>
public sealed class IndexChunk
{
    public long Id { get; set; }

    public string Root { get; set; } = "";

    public string RelativePath { get; set; } = "";

    public int StartLine { get; set; }

    public int EndLine { get; set; }

    public string Text { get; set; } = "";

    public string ContentHash { get; set; } = "";

    /// <summary>float32 vector as a BLOB (see Data/Core VectorCodec).</summary>
    public byte[] Embedding { get; set; } = [];
}

