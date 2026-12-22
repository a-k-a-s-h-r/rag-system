namespace LocalRag.Core.Chunking;

/// <summary>
/// One piece of a document. It remembers where it came from, so answers can cite it.
/// </summary>
/// <param name="DocumentPath">The document's path, as in <c>LoadedDocument.Path</c>.</param>
/// <param name="DocumentTitle">The document's title.</param>
/// <param name="Headings">The headings above this chunk, from the top level down, for example ["Expenses Guide", "Travel", "Hotels"].</param>
/// <param name="Index">The position of this chunk in its document, starting at 0.</param>
/// <param name="Text">The chunk's own text, without the title or headings.</param>
public sealed record Chunk(
    string DocumentPath,
    string DocumentTitle,
    IReadOnlyList<string> Headings,
    int Index,
    string Text)
{
    /// <summary>A name for this chunk that stays the same while the document stays the same.</summary>
    public string Id => $"{DocumentPath}#{Index}";

    /// <summary>For example "Expenses Guide > Travel > Hotels". Empty if the text is above the first heading.</summary>
    public string HeadingPath => string.Join(" > ", Headings);

    /// <summary>
    /// The text that gets embedded and keyword-searched: a label with the title and heading path, then the chunk text.
    /// The embedding prefix ("search_document: ") is added later by whoever calls the embedding model.
    /// </summary>
    public string SearchText => $"{Label}\n{Text}";

    private string Label =>
        Headings.Count == 0 ? DocumentTitle
        : Headings[0] == DocumentTitle ? HeadingPath
        : $"{DocumentTitle} > {HeadingPath}";
}
