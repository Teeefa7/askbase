using AskBase.Api.Data;
using AskBase.Api.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace AskBase.Api.Ai;

public record SearchHit(int ChunkId, int DocumentId, string DocumentTitle, int Page, string Text, float Score);

/// <summary>Ingests documents (extract, chunk, embed, store) and finds the passages closest to a question.</summary>
public class DocumentIndex(AppDbContext db, IEmbeddingGenerator<string, Embedding<float>> embedder, ILogger<DocumentIndex> log)
{
    public const long MaxBytes = 10 * 1024 * 1024;
    private string ModelId => embedder.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId ?? "unknown";

    public async Task<Document> IngestAsync(Stream content, string fileName, string? title = null, CancellationToken ct = default)
    {
        var pages = TextExtractor.Extract(content, fileName);
        var chunks = Chunker.Split(pages);
        if (chunks.Count == 0) throw new InvalidOperationException("No readable text was found in the file.");

        var vectors = await EmbedAsync(chunks.Select(c => c.Text).ToList(), ct);
        var doc = new Document
        {
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName).Replace('-', ' ').Replace('_', ' ') : title.Trim(),
            FileName = fileName,
            ContentType = Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant(),
            SizeBytes = content.CanSeek ? content.Length : 0,
            Pages = pages.Count,
            ChunkCount = chunks.Count,
            EmbeddingModel = ModelId,
        };
        for (var i = 0; i < chunks.Count; i++)
            doc.Chunks.Add(new Chunk { Page = chunks[i].Page, Index = chunks[i].Index, Text = chunks[i].Text, Embedding = VectorMath.ToBytes(vectors[i]) });
        db.Documents.Add(doc);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Indexed {File}: {Pages} pages, {Chunks} chunks with {Model}", fileName, pages.Count, chunks.Count, ModelId);
        return doc;
    }

    public async Task<List<SearchHit>> SearchAsync(string query, int top = 5, int[]? documentIds = null, CancellationToken ct = default)
    {
        var q = (await EmbedAsync([query], ct))[0];
        var rows = await db.Chunks.AsNoTracking()
            .Where(c => documentIds == null || documentIds.Length == 0 || documentIds.Contains(c.DocumentId))
            .Select(c => new { c.Id, c.DocumentId, c.Document!.Title, c.Page, c.Text, c.Embedding })
            .ToListAsync(ct);
        // Hybrid search: vector similarity plus BM25 keyword score, each scaled to 0..1, averaged.
        // Brute force is fine for thousands of chunks; for millions, use SQL Server 2025 VECTOR_DISTANCE
        // or a vector index (Azure AI Search, Qdrant) behind this same method.
        var keyword = Bm25(query, rows.Select(r => r.Text).ToList());
        var maxKw = keyword.DefaultIfEmpty(0).Max();
        return rows.Select((r, i) =>
            {
                var vector = VectorMath.Similarity(q, VectorMath.FromBytes(r.Embedding));
                var kw = maxKw > 0 ? (float)(keyword[i] / maxKw) : 0f;
                return new SearchHit(r.Id, r.DocumentId, r.Title, r.Page, r.Text, 0.5f * vector + 0.5f * kw * Math.Max(vector, 0.3f));
            })
            .Where(h => h.Score > 0.05f)
            .OrderByDescending(h => h.Score).Take(top).ToList();
    }

    private static double[] Bm25(string query, List<string> docs, double k1 = 1.2, double b = 0.75)
    {
        var terms = LocalEmbeddingGenerator.Terms(query).Distinct().ToList();
        var tokenized = docs.Select(LocalEmbeddingGenerator.Terms).ToList();
        var avg = tokenized.Count == 0 ? 1 : tokenized.Average(t => t.Count);
        var df = terms.ToDictionary(t => t, t => tokenized.Count(d => d.Contains(t)));
        return tokenized.Select(d =>
        {
            double score = 0;
            foreach (var t in terms)
            {
                var tf = d.Count(x => x == t);
                if (tf == 0) continue;
                var idf = Math.Log(1 + (docs.Count - df[t] + 0.5) / (df[t] + 0.5));
                score += idf * tf * (k1 + 1) / (tf + k1 * (1 - b + b * d.Count / avg));
            }
            return score;
        }).ToArray();
    }

    /// <summary>Re-embeds every chunk, for example after switching to a different embedding model.</summary>
    public async Task<int> ReindexAllAsync(CancellationToken ct = default)
    {
        var docs = await db.Documents.Include(d => d.Chunks).ToListAsync(ct);
        foreach (var d in docs)
        {
            var vectors = await EmbedAsync(d.Chunks.Select(c => c.Text).ToList(), ct);
            for (var i = 0; i < d.Chunks.Count; i++) d.Chunks[i].Embedding = VectorMath.ToBytes(vectors[i]);
            d.EmbeddingModel = ModelId;
        }
        await db.SaveChangesAsync(ct);
        return docs.Sum(d => d.Chunks.Count);
    }

    private async Task<List<float[]>> EmbedAsync(List<string> texts, CancellationToken ct)
    {
        var result = new List<float[]>(texts.Count);
        foreach (var batch in texts.Chunk(64))
        {
            var e = await embedder.GenerateAsync(batch, cancellationToken: ct);
            result.AddRange(e.Select(x => x.Vector.ToArray()));
        }
        return result;
    }
}
