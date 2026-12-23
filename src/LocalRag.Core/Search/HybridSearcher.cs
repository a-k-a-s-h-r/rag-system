namespace LocalRag.Core.Search;

/// <summary>
/// Hybrid search: asks the vector index (meaning) and the keyword index (exact words),
/// then merges the two lists with RRF (see <see cref="RankFusion"/>).
/// The two indexes do not know about each other. Only this class knows about both.
/// </summary>
public sealed class HybridSearcher(VectorIndex vectorIndex, Bm25Index keywordIndex)
{
    /// <param name="topK">How many chunks to return after merging.</param>
    /// <param name="candidatesPerMethod">How many chunks to take from each method before merging.</param>
    /// <param name="k">The RRF constant. See <see cref="RankFusion.DefaultK"/>.</param>
    public async Task<IReadOnlyList<HybridHit>> SearchAsync(
        string question,
        int topK = 5,
        int candidatesPerMethod = 20,
        int k = RankFusion.DefaultK,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(topK, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(candidatesPerMethod, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(k);

        var vectorHits = await vectorIndex.SearchAsync(question, candidatesPerMethod, cancellationToken);
        var keywordHits = keywordIndex.Search(question, candidatesPerMethod);
        return RankFusion.Fuse(vectorHits, keywordHits, topK, k);
    }
}
