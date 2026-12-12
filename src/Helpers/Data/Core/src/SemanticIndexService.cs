using System.Security.Cryptography;

using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Database;

using Microsoft.EntityFrameworkCore;

namespace AiDevHelpers.Data.Core;

public sealed record SourceFile(string RelativePath, string Text);

public sealed record SemanticHit(string RelativePath, int StartLine, int EndLine, string Text, double Score);

public sealed record IndexRunStats(int ChunksTotal, int ChunksEmbedded, int ChunksRemoved);

/// <summary>
///     Chunked, embedded index of one root's text files. Chunks are line windows; a window is re-embedded only
///     when its text changed. Embedding calls run outside the write gate; writes go through the unit of work.
/// </summary>
public sealed class SemanticIndexService(IUnitOfWork uow, IEmbedder embedder)
{
    public const int WindowLines = 60;

    private const int EmbedBatch = 32;

    private sealed record Desired(string Path, int Start, int End, string Text, string Hash);

    private sealed record ChunkRow(string RelativePath, int StartLine, int EndLine, string Text, byte[] Embedding);

    public async Task<IndexRunStats> IndexAsync(string root, IReadOnlyList<SourceFile> files, CancellationToken ct = default)
    {
        string key = Path.GetFullPath(root);
        List<Desired> desired = files.SelectMany(Chunk).ToList();
        HashSet<(string, int)> wanted = desired.Select(d => (d.Path, d.Start)).ToHashSet();

        Dictionary<(string, int), (int End, string Hash)> known = await uow.ReadAsync(
            (ctx, c) => KnownAsync((AiDevDbContext)ctx, key, c), ct);

        List<Desired> toEmbed = desired
            .Where(d => !(known.TryGetValue((d.Path, d.Start), out (int End, string Hash) k) && k.End == d.End && k.Hash == d.Hash))
            .ToList();

        List<float[]> vectors = new(toEmbed.Count);
        for (int i = 0; i < toEmbed.Count; i += EmbedBatch)
        {
            List<string> batch = toEmbed.Skip(i).Take(EmbedBatch).Select(d => d.Text).ToList();
            vectors.AddRange(await embedder.EmbedAsync(batch, ct));
        }

        int removed = await uow.ExecuteAsync(async (ctx, c) =>
        {
            AiDevDbContext db = (AiDevDbContext)ctx;
            List<IndexChunk> existing = await db.Chunks.Where(x => x.Root == key).ToListAsync(c);
            Dictionary<(string, int), IndexChunk> byKey = existing.ToDictionary(x => (x.RelativePath, x.StartLine));

            int gone = 0;
            foreach (IndexChunk row in existing.Where(e => !wanted.Contains((e.RelativePath, e.StartLine))))
            {
                db.Chunks.Remove(row);
                gone++;
            }

            for (int i = 0; i < toEmbed.Count; i++)
            {
                Desired d = toEmbed[i];
                byte[] blob = VectorCodec.ToBytes(vectors[i]);
                if (byKey.TryGetValue((d.Path, d.Start), out IndexChunk? row))
                {
                    row.EndLine = d.End;
                    row.Text = d.Text;
                    row.ContentHash = d.Hash;
                    row.Embedding = blob;
                }
                else
                {
                    db.Chunks.Add(new IndexChunk
                    {
                        Root = key,
                        RelativePath = d.Path,
                        StartLine = d.Start,
                        EndLine = d.End,
                        Text = d.Text,
                        ContentHash = d.Hash,
                        Embedding = blob,
                    });
                }
            }

            _ = await db.SaveChangesAsync(c);
            return gone;
        }, ct);

        return new IndexRunStats(desired.Count, toEmbed.Count, removed);
    }

    public async Task<IReadOnlyList<SemanticHit>> SearchAsync(string root, string query, int topK = 5, CancellationToken ct = default)
    {
        float[] q = (await embedder.EmbedAsync([query], ct))[0];
        string key = Path.GetFullPath(root);
        List<ChunkRow> rows = await uow.ReadAsync(
            (ctx, c) => ((AiDevDbContext)ctx).Chunks
                .Where(x => x.Root == key)
                .Select(x => new ChunkRow(x.RelativePath, x.StartLine, x.EndLine, x.Text, x.Embedding))
                .ToListAsync(c),
            ct);

        // Cosine similarity is computed here, not in SQL: SQLite has no vector distance, and the root filter already narrowed the rows.
        return rows
            .Select(r => (Row: r, Score: Cosine(q, VectorCodec.FromBytes(r.Embedding))))
            .OrderByDescending(x => x.Score)
            .Take(topK)
            .Select(x => new SemanticHit(x.Row.RelativePath, x.Row.StartLine, x.Row.EndLine, x.Row.Text, Math.Round(x.Score, 3)))
            .ToList();
    }

    public Task<int> CountChunksAsync(string root, CancellationToken ct = default)
    {
        string key = Path.GetFullPath(root);
        return uow.ReadAsync((ctx, c) => ((AiDevDbContext)ctx).Chunks.CountAsync(x => x.Root == key, c), ct);
    }

    private static async Task<Dictionary<(string, int), (int End, string Hash)>> KnownAsync(AiDevDbContext db, string key, CancellationToken ct)
    {
        List<IndexChunk> rows = await db.Chunks.Where(x => x.Root == key).ToListAsync(ct);
        return rows.ToDictionary(x => (x.RelativePath, x.StartLine), x => (x.EndLine, x.ContentHash));
    }

    private static IEnumerable<Desired> Chunk(SourceFile file)
    {
        string[] lines = file.Text.Split('\n');
        for (int start = 0; start < lines.Length; start += WindowLines)
        {
            int count = Math.Min(WindowLines, lines.Length - start);
            string text = string.Join('\n', lines, start, count);
            if (text.Trim().Length == 0)
            {
                continue;
            }

            string hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
            yield return new Desired(file.RelativePath, start + 1, start + count, text, hash);
        }
    }

    private static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
        {
            return 0;
        }

        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        double denom = Math.Sqrt(na) * Math.Sqrt(nb);
        return denom == 0 ? 0 : dot / denom;
    }
}

