using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace AskBase.Api.Ai;

/// <summary>
/// Offline embeddings: hashed word and word-pair features (TF, log-scaled), normalized to unit length.
/// Good lexical search with no API key; switch AI:EmbeddingModel to a real model for semantic search.
/// </summary>
public partial class LocalEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public const int Dimensions = 1024;
    public const string ModelId = "local-hash-1024";
    private static readonly HashSet<string> Stop = ["the", "a", "an", "and", "or", "of", "to", "in", "on", "for", "is", "are", "be", "by", "with", "at", "as", "it", "this", "that", "we", "our", "you", "your", "what", "how", "do", "does", "can", "i"];

    public EmbeddingGeneratorMetadata Metadata { get; } = new("local", null, ModelId, Dimensions);

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken ct = default)
    {
        var result = new GeneratedEmbeddings<Embedding<float>>(values.Select(v => new Embedding<float>(Embed(v))));
        return Task.FromResult(result);
    }

    public static float[] Embed(string text)
    {
        var v = new float[Dimensions];
        var words = Terms(text);
        void Add(string f, float w) => v[(int)((uint)StableHash(f) % Dimensions)] += w;
        for (var i = 0; i < words.Count; i++)
        {
            Add(words[i], 1f);
            if (i + 1 < words.Count) Add(words[i] + "_" + words[i + 1], 0.6f);
        }
        for (var i = 0; i < v.Length; i++) v[i] = v[i] > 0 ? 1 + MathF.Log(v[i]) : 0;
        var norm = MathF.Sqrt(v.Sum(x => x * x));
        if (norm > 0) for (var i = 0; i < v.Length; i++) v[i] /= norm;
        return v;
    }

    /// <summary>Lower-cased, stemmed words without stop words. Shared with the keyword (BM25) scorer.</summary>
    public static List<string> Terms(string text) =>
        Word().Matches(text.ToLowerInvariant()).Select(m => Stem(m.Value)).Where(w => !Stop.Contains(w)).ToList();

    // Light stemming so "returns", "returned" and "return" match.
    private static string Stem(string w) =>
        w.Length > 5 && w.EndsWith("ing") ? w[..^3] :
        w.Length > 4 && w.EndsWith("ed") ? w[..^2] :
        w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w;

    private static int StableHash(string s)
    {
        unchecked
        {
            var h = (int)2166136261;
            foreach (var c in s) h = (h ^ c) * 16777619;
            return h;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(EmbeddingGeneratorMetadata) ? Metadata : serviceType.IsInstanceOfType(this) ? this : null;
    public void Dispose() { }

    [GeneratedRegex(@"[\p{L}\p{N}]+")] private static partial Regex Word();
}
