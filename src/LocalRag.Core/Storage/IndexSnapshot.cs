using LocalRag.Core.Chunking;
using LocalRag.Core.Search;

namespace LocalRag.Core.Storage;

/// <summary>
/// Everything a search needs, built together from the same chunks, and never changed afterwards:
/// the chunks, the vector index, the keyword index and the hybrid searcher.
/// When documents change, a NEW snapshot is built next to this one and swapped in (see <see cref="SnapshotHolder"/>).
/// So the vector index and the keyword index of one snapshot always describe the same chunks,
/// and a search that started on this snapshot can finish on it, whatever happens meanwhile.
/// </summary>
public sealed class IndexSnapshot
{
    private IndexSnapshot(int version, VectorIndex vector, Bm25Index keyword)
    {
        Version = version;
        Vector = vector;
        Keyword = keyword;
        Searcher = new HybridSearcher(vector, keyword);
    }

    /// <summary>1 for the first snapshot, then 2, 3 and so on. It shows which snapshot a result came from.</summary>
    public int Version { get; }

    public VectorIndex Vector { get; }

    public Bm25Index Keyword { get; }

    public HybridSearcher Searcher { get; }

    public IReadOnlyList<Chunk> Chunks => Vector.Chunks;

    /// <summary>Builds the keyword index from the chunks of the vector index. That takes milliseconds.</summary>
    public static IndexSnapshot Create(int version, VectorIndex vector) =>
        new(version, vector, new Bm25Index(vector.Chunks));

    /// <summary>Hybrid search on this snapshot.</summary>
    public Task<IReadOnlyList<HybridHit>> SearchAsync(
        string question,
        int topK = 5,
        int candidatesPerMethod = 20,
        int k = RankFusion.DefaultK,
        CancellationToken cancellationToken = default) =>
        Searcher.SearchAsync(question, topK, candidatesPerMethod, k, cancellationToken);
}
