using LocalRag.Core.Chunking;
using LocalRag.Core.Search;
using LocalRag.Core.Storage;

namespace LocalRag.Eval;

/// <summary>
/// What the evaluator needs from a search system: its chunks and its three searches.
/// The hand-built snapshot implements it (<see cref="SnapshotTarget"/>), and so does the library version in Step 11,
/// so both are measured by exactly the same code.
/// </summary>
public interface ISearchTarget
{
    IReadOnlyList<Chunk> Chunks { get; }

    Task<IReadOnlyList<SearchHit>> VectorSearchAsync(string question, int top);

    IReadOnlyList<SearchHit> KeywordSearch(string question, int top);

    /// <summary>The system's own hybrid search, as the app would run it.</summary>
    Task<IReadOnlyList<HybridHit>> HybridSearchAsync(string question, int topK, int candidatesPerMethod, int k);
}

/// <summary>The hand-built version: an <see cref="IndexSnapshot"/>.</summary>
public sealed class SnapshotTarget(IndexSnapshot snapshot) : ISearchTarget
{
    public IReadOnlyList<Chunk> Chunks => snapshot.Chunks;

    public Task<IReadOnlyList<SearchHit>> VectorSearchAsync(string question, int top) => snapshot.Vector.SearchAsync(question, top);

    public IReadOnlyList<SearchHit> KeywordSearch(string question, int top) => snapshot.Keyword.Search(question, top);

    public Task<IReadOnlyList<HybridHit>> HybridSearchAsync(string question, int topK, int candidatesPerMethod, int k) =>
        snapshot.Searcher.SearchAsync(question, topK, candidatesPerMethod, k);
}
