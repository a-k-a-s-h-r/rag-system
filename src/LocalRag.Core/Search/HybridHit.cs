using LocalRag.Core.Chunking;

namespace LocalRag.Core.Search;

/// <summary>One result of hybrid search.</summary>
/// <param name="Chunk">The chunk that was found.</param>
/// <param name="Score">The RRF (Reciprocal Rank Fusion) score: the sum of 1 / (k + rank) over the lists the chunk is in. Higher is better. It only makes sense inside one result list.</param>
/// <param name="Rank">Position in the hybrid result list, starting at 1.</param>
/// <param name="VectorRank">Rank in the vector search list, or null if vector search did not return this chunk.</param>
/// <param name="KeywordRank">Rank in the keyword search list, or null if keyword search did not return this chunk.</param>
public sealed record HybridHit(Chunk Chunk, double Score, int Rank, int? VectorRank, int? KeywordRank);
