namespace AiDevHelpers.MCP.Core.Semantic;

/// <summary>Settings for the semantic index, read from the "SemanticIndex" configuration section.</summary>
public sealed class SemanticIndexOptions
{
    /// <summary>Embedding model name on the model server (Ollama at the ModelServerAddress).</summary>
    public string EmbedModel { get; set; } = "qwen3-embedding:0.6b";
}
