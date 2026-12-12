using System.Net;
using System.Text;

using Xunit;

namespace AiDevHelpers.Data.Core.Tests;

public sealed class OllamaEmbedderTests
{
    private sealed class FixedHandler(string json, Action<string> onRequest) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            onRequest(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static HttpClient Client(string json, Action<string> onRequest) =>
        new(new FixedHandler(json, onRequest)) { BaseAddress = new Uri("http://localhost:11435") };

    [Fact]
    public async Task Posts_model_and_inputs_and_returns_one_vector_per_input()
    {
        string sent = "";
        OllamaEmbedder embedder = new(Client("""{"embeddings":[[1,0],[0,1]]}""", s => sent = s), "embed-model");

        IReadOnlyList<float[]> vectors = await embedder.EmbedAsync(["a", "b"]);

        Assert.Contains("\"model\":\"embed-model\"", sent);
        Assert.Contains("\"input\":[\"a\",\"b\"]", sent);
        Assert.Equal(2, vectors.Count);
        Assert.Equal(new float[] { 0, 1 }, vectors[1]);
    }

    [Fact]
    public async Task A_router_error_is_raised_not_swallowed()
    {
        OllamaEmbedder embedder = new(Client("""{"error":"Embed model unavailable"}""", _ => { }), "embed-model");

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => embedder.EmbedAsync(["a"]));

        Assert.Contains("Embed model unavailable", ex.Message);
    }
}

