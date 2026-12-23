using LocalRag.Core.Chunking;

namespace LocalRag.Core.Search;

/// <summary>One search result.</summary>
/// <param name="Chunk">The chunk that was found.</param>
/// <param name="Score">The score of the method that found it. Vector search: cosine similarity, from -1 to 1. Keyword search: BM25, 0 or more. Scores of different methods cannot be compared with each other. Higher is better.</param>
/// <param name="Rank">Position in the result list, starting at 1.</param>
public sealed record SearchHit(Chunk Chunk, float Score, int Rank);
