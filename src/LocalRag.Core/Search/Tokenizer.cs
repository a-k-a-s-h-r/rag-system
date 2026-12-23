using System.Text.RegularExpressions;

namespace LocalRag.Core.Search;

/// <summary>
/// Cuts text into lower case words for keyword search.
/// A word is letters and digits. A "-" or "_" between two letters or digits keeps them together,
/// so an error code like ERR-4291 stays one word. Very common English words are dropped.
/// </summary>
public static partial class Tokenizer
{
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "do", "does", "for", "from",
        "has", "have", "how", "i", "in", "is", "it", "my", "of", "on", "or", "our", "that",
        "the", "to", "was", "we", "what", "when", "where", "which", "who", "will", "with", "you", "your",
    };

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[-_][\p{L}\p{N}]+)*")]
    private static partial Regex Word();

    /// <summary>Returns the words of the text in order. The same word can appear many times.</summary>
    public static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        foreach (Match match in Word().Matches(text))
        {
            var word = match.Value.ToLowerInvariant();
            if (!StopWords.Contains(word))
            {
                tokens.Add(word);
            }
        }
        return tokens;
    }
}
