namespace LocalRag.Core.Chunking;

public sealed class ChunkerOptions
{
    /// <summary>A chunk's own text is never longer than this many characters.</summary>
    public int MaxChars { get; init; } = 1200;

    /// <summary>
    /// How much of the end of a chunk is repeated at the start of the next chunk of the same section.
    /// It protects a sentence that falls on the border between two chunks.
    /// </summary>
    public int OverlapChars { get; init; } = 150;
}
