using LocalRag.Core.Answering;
using LocalRag.Core.Search;

namespace LocalRag.Api;

public sealed record AskRequest(string? Question);

/// <summary>One source as the page sees it. N is the number the model used, so [1] is N = 1.</summary>
public sealed record SourceDto(
    int N,
    string Document,
    string Section,
    string Text,
    double Score,
    int Rank,
    int? VectorRank,
    int? KeywordRank)
{
    public static SourceDto From(int n, HybridHit hit) => new(
        n,
        hit.Chunk.DocumentPath,
        hit.Chunk.HeadingPath,
        hit.Chunk.Text,
        hit.Score,
        hit.Rank,
        hit.VectorRank,
        hit.KeywordRank);
}

public sealed record CitationDto(string Status, IReadOnlyList<int> Valid, IReadOnlyList<int> Invalid)
{
    public static CitationDto From(CitationCheck check) => new(check.Status.ToString(), check.Valid, check.Invalid);
}

public sealed record DoneDto(string Text, CitationDto Citations);

public sealed record ErrorDto(string Error);
