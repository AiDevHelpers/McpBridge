namespace AiDevHelpers.Data.Core;

/// <summary>Turns text into vectors. The production implementation calls the model server (Ollama, localhost:11435).</summary>
public interface IEmbedder
{
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default);
}

