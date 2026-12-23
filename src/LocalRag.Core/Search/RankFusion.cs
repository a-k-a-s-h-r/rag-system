namespace LocalRag.Core.Search;

/// <summary>
/// Merges two ranked lists into one with RRF (Reciprocal Rank Fusion).
/// Every list gives a chunk 1 / (k + rank) points, and the points are added up.
/// A chunk that both lists like gets points twice, so agreement beats a single first place.
/// Only the ranks are used, never the scores, because cosine scores and BM25 scores are on different scales.
/// </summary>
public static class RankFusion
{
    /// <summary>The usual value of k. A bigger k makes the gap between rank 1 and rank 2 smaller.</summary>
    public const int DefaultK = 60;

    public static IReadOnlyList<HybridHit> Fuse(
        IReadOnlyList<SearchHit> vectorHits,
        IReadOnlyList<SearchHit> keywordHits,
        int topK = 5,
        int k = DefaultK)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(topK, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(k);

        var entries = new Dictionary<string, Entry>();
        foreach (var hit in vectorHits)
        {
            Get(entries, hit).VectorRank = hit.Rank;
        }
        foreach (var hit in keywordHits)
        {
            Get(entries, hit).KeywordRank = hit.Rank;
        }

        return entries.Values
            .Select(e => (Entry: e, Score: Points(e.VectorRank, k) + Points(e.KeywordRank, k)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.Hit.Chunk.DocumentPath, StringComparer.Ordinal) // equal scores keep document order,
            .ThenBy(x => x.Entry.Hit.Chunk.Index)                                // so results are the same every time
            .Take(topK)
            .Select((x, i) => new HybridHit(x.Entry.Hit.Chunk, x.Score, i + 1, x.Entry.VectorRank, x.Entry.KeywordRank))
            .ToList();
    }

    private static double Points(int? rank, int k) => rank is null ? 0 : 1.0 / (k + rank.Value);

    private static Entry Get(Dictionary<string, Entry> entries, SearchHit hit)
    {
        var id = hit.Chunk.Id;
        if (!entries.TryGetValue(id, out var entry))
        {
            entry = new Entry(hit);
            entries[id] = entry;
        }
        return entry;
    }

    private sealed class Entry(SearchHit hit)
    {
        public SearchHit Hit { get; } = hit;
        public int? VectorRank { get; set; }
        public int? KeywordRank { get; set; }
    }
}
