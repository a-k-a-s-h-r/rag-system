using LocalRag.Core.Chunking;

namespace LocalRag.Core.Search;

/// <summary>One search result.</summary>
/// <param name="Chunk">The chunk that was found.</param>
/// <param name="Score">Cosine similarity, from -1 to 1. Higher means closer in meaning.</param>
/// <param name="Rank">Position in the result list, starting at 1.</param>
public sealed record SearchHit(Chunk Chunk, float Score, int Rank);
