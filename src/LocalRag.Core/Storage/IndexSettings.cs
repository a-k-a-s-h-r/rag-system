using LocalRag.Core.Chunking;
using LocalRag.Core.Ollama;
using LocalRag.Core.Search;

namespace LocalRag.Core.Storage;

/// <summary>
/// Everything that changes what the saved vectors mean. If any of these differ from the settings
/// the index was built with, the saved vectors are useless and everything must be rebuilt:
/// another embedding model makes different vectors, a different prefix changes the text that was embedded,
/// and different chunk sizes make different chunks.
/// </summary>
public sealed record IndexSettings(
    string EmbeddingModel,
    string DocumentPrefix,
    string QueryPrefix,
    int MaxChars,
    int OverlapChars)
{
    public static IndexSettings From(OllamaOptions ollama, ChunkerOptions chunker) => new(
        ollama.EmbeddingModel,
        EmbeddingPrefixes.Document,
        EmbeddingPrefixes.Query,
        chunker.MaxChars,
        chunker.OverlapChars);

    /// <summary>Names the settings that differ from another set, for a message such as "embedding model changed".</summary>
    public IReadOnlyList<string> Differences(IndexSettings other)
    {
        var differences = new List<string>();
        if (EmbeddingModel != other.EmbeddingModel) differences.Add("embedding model");
        if (DocumentPrefix != other.DocumentPrefix || QueryPrefix != other.QueryPrefix) differences.Add("embedding prefix");
        if (MaxChars != other.MaxChars || OverlapChars != other.OverlapChars) differences.Add("chunk size");
        return differences;
    }
}
