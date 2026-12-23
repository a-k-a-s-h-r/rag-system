using LocalRag.Core;

namespace LocalRag.Tests;

/// <summary>
/// A pretend embedding model for tests. It makes one number per vocabulary word: how often that word appears.
/// Texts about the same words get close vectors, so we can test search without Ollama.
/// It also remembers every request, so tests can check batching and prefixes.
/// </summary>
internal sealed class KeywordEmbeddingModel(params string[] vocabulary) : IEmbeddingModel
{
    public List<IReadOnlyList<string>> Requests { get; } = [];

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        Requests.Add(texts);
        IReadOnlyList<float[]> vectors = texts.Select(Embed).ToList();
        return Task.FromResult(vectors);
    }

    private float[] Embed(string text)
    {
        var lower = text.ToLowerInvariant();
        return vocabulary.Select(word => (float)CountOf(lower, word)).ToArray();
    }

    private static int CountOf(string text, string word)
    {
        var count = 0;
        for (var i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal))
        {
            count++;
        }
        return count;
    }
}
