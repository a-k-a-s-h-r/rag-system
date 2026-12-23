using LocalRag.Core.Chunking;

namespace LocalRag.Core.Search;

/// <summary>
/// Chunks with their vectors, kept in memory. A search compares the question with every chunk.
/// This is exact (it never misses the true closest chunk) and fast enough for thousands of chunks.
/// </summary>
public sealed class VectorIndex
{
    private readonly IEmbeddingModel _embedder;
    private readonly IReadOnlyList<Chunk> _chunks;
    private readonly float[][] _vectors; // normalized, same order as _chunks

    private VectorIndex(IEmbeddingModel embedder, IReadOnlyList<Chunk> chunks, float[][] vectors)
    {
        _embedder = embedder;
        _chunks = chunks;
        _vectors = vectors;
    }

    public int Count => _chunks.Count;

    /// <summary>
    /// Embeds every chunk and builds the index. Each chunk's SearchText gets the document prefix.
    /// The chunks are sent in batches, so one request never gets too big.
    /// </summary>
    public static async Task<VectorIndex> BuildAsync(
        IReadOnlyList<Chunk> chunks,
        IEmbeddingModel embedder,
        int batchSize = 16,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        var vectors = new float[chunks.Count][];
        for (var start = 0; start < chunks.Count; start += batchSize)
        {
            var batch = chunks.Skip(start).Take(batchSize).ToList();
            var texts = batch.Select(c => EmbeddingPrefixes.Document + c.SearchText).ToList();

            var embedded = await embedder.EmbedAsync(texts, cancellationToken);
            if (embedded.Count != batch.Count)
            {
                throw new InvalidOperationException(
                    $"The embedding model returned {embedded.Count} vectors for {batch.Count} texts.");
            }
            for (var i = 0; i < batch.Count; i++)
            {
                vectors[start + i] = VectorMath.Normalize(embedded[i]);
            }
        }

        if (vectors.Length > 0 && vectors.Any(v => v.Length != vectors[0].Length))
        {
            throw new InvalidOperationException("The embedding model returned vectors of different lengths.");
        }
        return new VectorIndex(embedder, chunks, vectors);
    }

    /// <summary>Embeds the question (with the query prefix) and returns the closest chunks, best first.</summary>
    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string question, int topK = 20, CancellationToken cancellationToken = default)
    {
        var vector = await _embedder.EmbedAsync(EmbeddingPrefixes.Query + question, cancellationToken);
        return Search(vector, topK);
    }

    /// <summary>Returns the closest chunks for a question vector that is already made. Best first, ranks start at 1.</summary>
    public IReadOnlyList<SearchHit> Search(float[] questionVector, int topK = 20)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(topK, 1);
        if (_chunks.Count == 0)
        {
            return [];
        }

        var query = VectorMath.Normalize(questionVector);
        return Enumerable.Range(0, _chunks.Count)
            .Select(i => (Position: i, Score: VectorMath.Dot(query, _vectors[i])))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Position) // equal scores keep document order, so results are the same every time
            .Take(topK)
            .Select((x, i) => new SearchHit(_chunks[x.Position], x.Score, i + 1))
            .ToList();
    }
}
