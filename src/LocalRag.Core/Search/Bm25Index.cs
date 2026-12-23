using LocalRag.Core.Chunking;

namespace LocalRag.Core.Search;

/// <summary>
/// Keyword search with BM25 (Best Matching 25). It scores a chunk higher when
/// (1) the question's words appear in it, more times meaning more points but with less and less extra credit,
/// (2) those words are rare across all chunks, and
/// (3) the chunk is short, because a word in a short chunk says more than the same word in a long one.
/// Nothing here needs Ollama: it only counts words.
/// </summary>
public sealed class Bm25Index
{
    private readonly IReadOnlyList<Chunk> _chunks;
    private readonly double _k1;
    private readonly double _b;
    private readonly Dictionary<string, int>[] _termCounts; // per chunk: word -> how many times
    private readonly int[] _lengths;                         // per chunk: number of words
    private readonly Dictionary<string, int> _chunksWithWord = new(); // word -> in how many chunks
    private readonly double _averageLength;

    /// <param name="k1">How fast extra repeats of a word stop helping. Higher means repeats count longer.</param>
    /// <param name="b">How much chunk length matters. 0 ignores length, 1 fully corrects for it.</param>
    public Bm25Index(IReadOnlyList<Chunk> chunks, double k1 = 1.2, double b = 0.75)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(k1);
        ArgumentOutOfRangeException.ThrowIfLessThan(b, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(b, 1);

        _chunks = chunks;
        _k1 = k1;
        _b = b;
        _termCounts = new Dictionary<string, int>[chunks.Count];
        _lengths = new int[chunks.Count];

        for (var i = 0; i < chunks.Count; i++)
        {
            var tokens = Tokenizer.Tokenize(chunks[i].SearchText);
            var counts = new Dictionary<string, int>();
            foreach (var token in tokens)
            {
                counts[token] = counts.GetValueOrDefault(token) + 1;
            }
            _termCounts[i] = counts;
            _lengths[i] = tokens.Count;
            foreach (var word in counts.Keys)
            {
                _chunksWithWord[word] = _chunksWithWord.GetValueOrDefault(word) + 1;
            }
        }

        _averageLength = chunks.Count == 0 ? 0 : _lengths.Average();
    }

    public int Count => _chunks.Count;

    /// <summary>
    /// Returns the chunks that share at least one word with the question, best first, ranks start at 1.
    /// A chunk with no matching word is not returned, so the list can be shorter than topK or empty.
    /// </summary>
    public IReadOnlyList<SearchHit> Search(string question, int topK = 20)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(topK, 1);

        // Each distinct word counts once, so repeating a word in the question does not change the order.
        var words = Tokenizer.Tokenize(question).Distinct().ToList();
        if (words.Count == 0 || _chunks.Count == 0)
        {
            return [];
        }

        var idf = words.ToDictionary(w => w, Idf);

        return Enumerable.Range(0, _chunks.Count)
            .Select(i => (Position: i, Score: Score(i, words, idf)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Position) // equal scores keep document order, so results are the same every time
            .Take(topK)
            .Select((x, i) => new SearchHit(_chunks[x.Position], (float)x.Score, i + 1))
            .ToList();
    }

    private double Score(int position, List<string> words, Dictionary<string, double> idf)
    {
        var counts = _termCounts[position];
        var lengthPart = 1 - _b + _b * _lengths[position] / _averageLength;
        var score = 0.0;
        foreach (var word in words)
        {
            if (!counts.TryGetValue(word, out var tf))
            {
                continue;
            }
            score += idf[word] * tf * (_k1 + 1) / (tf + _k1 * lengthPart);
        }
        return score;
    }

    /// <summary>
    /// How rare a word is. ln(1 + (N - n + 0.5) / (n + 0.5)) where N is the number of chunks and n the number
    /// that contain the word. This form is never negative, even for a word that is in every chunk.
    /// </summary>
    private double Idf(string word)
    {
        var n = _chunksWithWord.GetValueOrDefault(word);
        return Math.Log(1 + (_chunks.Count - n + 0.5) / (n + 0.5));
    }
}
