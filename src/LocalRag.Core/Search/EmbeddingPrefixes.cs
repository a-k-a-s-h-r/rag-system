namespace LocalRag.Core.Search;

/// <summary>
/// nomic-embed-text needs a prefix in front of every text. Ollama does not add it, and search quality drops without it.
/// "search_document: " goes before each chunk, "search_query: " before each question.
/// </summary>
public static class EmbeddingPrefixes
{
    public const string Document = "search_document: ";
    public const string Query = "search_query: ";
}
