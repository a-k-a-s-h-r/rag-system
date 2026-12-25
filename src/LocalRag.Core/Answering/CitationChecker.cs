using System.Text.RegularExpressions;

namespace LocalRag.Core.Answering;

/// <summary>What the check found out about an answer.</summary>
public enum CitationStatus
{
    /// <summary>The answer is the fixed "not found" sentence.</summary>
    Refused,

    /// <summary>The answer cites at least one source and every cited number exists.</summary>
    Cited,

    /// <summary>The answer cites a number that does not exist, for example [7] when there are 5 sources.</summary>
    InvalidCitations,

    /// <summary>The answer is not a refusal and does not cite anything.</summary>
    NoCitations,
}

/// <param name="Status">The overall result.</param>
/// <param name="Valid">Cited numbers that exist, each once, in increasing order.</param>
/// <param name="Invalid">Cited numbers that do not exist (0, too big), each once, in increasing order.</param>
public sealed record CitationCheck(CitationStatus Status, IReadOnlyList<int> Valid, IReadOnlyList<int> Invalid);

/// <summary>
/// Checks that every [n] in an answer points to a source that was really given to the model.
/// It never changes the answer. A wrong citation stays visible, so it can be shown and counted.
/// It cannot check that a cited source really supports the sentence. That needs a human or a judge model.
/// </summary>
public static partial class CitationChecker
{
    public static CitationCheck Check(string answer, int sourceCount)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceCount);

        var numbers = new SortedSet<int>();
        foreach (Match match in Citation().Matches(answer))
        {
            foreach (var part in match.Groups[1].Value.Split(','))
            {
                // A number too big for int cannot be a real source number. It is kept as an invalid one.
                numbers.Add(int.TryParse(part.Trim(), out var n) ? n : int.MaxValue);
            }
        }

        var valid = numbers.Where(n => n >= 1 && n <= sourceCount).ToList();
        var invalid = numbers.Where(n => n < 1 || n > sourceCount).ToList();

        if (IsRefusal(answer))
        {
            return new CitationCheck(CitationStatus.Refused, valid, invalid);
        }
        var status = invalid.Count > 0 ? CitationStatus.InvalidCitations
            : valid.Count > 0 ? CitationStatus.Cited
            : CitationStatus.NoCitations;
        return new CitationCheck(status, valid, invalid);
    }

    /// <summary>
    /// True if the whole answer is the fixed sentence. Case, surrounding spaces, quotes and a missing final dot are ignored,
    /// because a small model often adds them. Any other extra text makes it a normal answer.
    /// </summary>
    public static bool IsRefusal(string answer)
    {
        var cleaned = answer.Trim().Trim('"', '\'', '`', '\u201C', '\u201D').Trim();
        var expected = PromptBuilder.NotFoundSentence;
        return string.Equals(cleaned, expected, StringComparison.OrdinalIgnoreCase)
            || string.Equals(cleaned, expected.TrimEnd('.'), StringComparison.OrdinalIgnoreCase);
    }

    // [1]  [12]  [1, 2]  [1,2,3]. Not [a], not [1a], not [].
    [GeneratedRegex(@"\[(\d+(?:\s*,\s*\d+)*)\]")]
    private static partial Regex Citation();
}
