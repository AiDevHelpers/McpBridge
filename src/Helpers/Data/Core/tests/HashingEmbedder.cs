using AiDevHelpers.Data.Core;

namespace AiDevHelpers.Data.Core.Tests;

/// <summary>Deterministic bag-of-words embedder for tests. Counts calls so tests can check incremental work.</summary>
internal sealed class HashingEmbedder : IEmbedder
{
    public const int Dimensions = 128;

    public int InputsEmbedded { get; private set; }

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default)
    {
        InputsEmbedded += inputs.Count;
        IReadOnlyList<float[]> result = inputs.Select(Vector).ToList();
        return Task.FromResult(result);
    }

    private static float[] Vector(string text)
    {
        float[] v = new float[Dimensions];
        foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            uint h = 2166136261;
            foreach (char c in word.ToLowerInvariant())
            {
                h = (h ^ c) * 16777619;
            }

            v[h % Dimensions] += 1f;
        }

        return v;
    }
}

