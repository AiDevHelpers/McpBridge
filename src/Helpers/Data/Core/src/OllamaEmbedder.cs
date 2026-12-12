using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace AiDevHelpers.Data.Core;

/// <summary>
///     Embeds through the model server router (<c>POST /api/embed</c>, Ollama-compatible). The HttpClient's
///     BaseAddress is the router (default http://localhost:11435). The router must have an embed model configured.
/// </summary>
public sealed class OllamaEmbedder(HttpClient http, string model) : IEmbedder
{
    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default)
    {
        if (inputs.Count == 0)
        {
            return [];
        }

        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/embed", new EmbedRequest(model, inputs), ct);
        EmbedResponse body = await response.Content.ReadFromJsonAsync<EmbedResponse>(ct)
            ?? throw new InvalidOperationException("The model server returned an empty embed response.");
        if (body.Error is not null)
        {
            throw new InvalidOperationException($"The model server could not embed: {body.Error}");
        }

        if (body.Embeddings is null || body.Embeddings.Count != inputs.Count)
        {
            throw new InvalidOperationException("The model server returned the wrong number of embeddings.");
        }

        return body.Embeddings.Select(e => e.ToArray()).ToList();
    }

    private sealed record EmbedRequest([property: JsonPropertyName("model")] string Model, [property: JsonPropertyName("input")] IReadOnlyList<string> Input);

    private sealed record EmbedResponse(
        [property: JsonPropertyName("embeddings")] List<float[]>? Embeddings,
        [property: JsonPropertyName("error")] string? Error);
}

