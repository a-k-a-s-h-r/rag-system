using System.Text.RegularExpressions;
using LocalRag.Core.Chunking;

namespace LocalRag.Core.Evaluation;

/// <summary>Decides whether a chunk is the right one for a question.</summary>
public static partial class EvidenceMatcher
{
    /// <summary>True if the chunk's own text contains the evidence. Case and spacing (also line breaks) are ignored.</summary>
    public static bool Matches(Chunk chunk, string evidence) =>
        Normalize(chunk.Text).Contains(Normalize(evidence), StringComparison.Ordinal);

    public static string Normalize(string text) => Spaces().Replace(text, " ").Trim().ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>
/// The two search scores, as plain functions. A rank is 1 for the first result. A null rank means the right chunk was not found.
/// </summary>
public static class RankMetrics
{
    /// <summary>The rank (1, 2, 3, ...) of the first chunk that is right, or null if none is.</summary>
    public static int? RankOf(IReadOnlyList<Chunk> ranked, Func<Chunk, bool> isRight)
    {
        for (var i = 0; i < ranked.Count; i++)
        {
            if (isRight(ranked[i]))
            {
                return i + 1;
            }
        }
        return null;
    }

    /// <summary>The share of questions whose right chunk was in the top <paramref name="k"/>. 0 to 1.</summary>
    public static double HitRate(IReadOnlyList<int?> ranks, int k)
    {
        RequireAny(ranks);
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        return ranks.Count(r => r is { } rank && rank <= k) / (double)ranks.Count;
    }

    /// <summary>
    /// MRR (Mean Reciprocal Rank): the average of 1 / rank. Rank 1 gives 1, rank 2 gives 0.5, not found gives 0.
    /// A rank beyond <paramref name="cutoff"/> counts as not found.
    /// </summary>
    public static double MeanReciprocalRank(IReadOnlyList<int?> ranks, int cutoff)
    {
        RequireAny(ranks);
        ArgumentOutOfRangeException.ThrowIfLessThan(cutoff, 1);
        return ranks.Sum(r => r is { } rank && rank <= cutoff ? 1.0 / rank : 0.0) / ranks.Count;
    }

    private static void RequireAny(IReadOnlyList<int?> ranks)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        if (ranks.Count == 0)
        {
            throw new ArgumentException("There are no ranks, so there is no score. Check that the question list has answerable questions.", nameof(ranks));
        }
    }
}

/// <summary>A simple check on an answer's text.</summary>
public static class AnswerChecks
{
    /// <summary>True if the answer contains every part. Case and spacing are ignored. No parts means true.</summary>
    public static bool ContainsAll(string answer, IEnumerable<string>? parts)
    {
        var text = EvidenceMatcher.Normalize(answer);
        return (parts ?? []).All(part => text.Contains(EvidenceMatcher.Normalize(part), StringComparison.Ordinal));
    }
}
