namespace LocalRag.Core.Storage;

/// <summary>A document file as it was when the index was built: its path and a hash of its bytes.</summary>
/// <param name="Path">The path relative to the documents folder, with "/" as separator.</param>
/// <param name="Hash">SHA-256 of the file's bytes, as lower case hex. Changes if and only if the file changes.</param>
public sealed record StoredDocument(string Path, string Hash);

/// <summary>A chunk with its vector, as written to the index file.</summary>
public sealed record StoredChunk(
    string DocumentPath,
    string DocumentTitle,
    string[] Headings,
    int Index,
    string Text,
    float[] Vector);

/// <summary>
/// What is written to <c>data/index.json</c>. This is plain data. The search objects
/// (<c>VectorIndex</c>, <c>Bm25Index</c>) are built from it when the app starts.
/// The keyword index is not stored, because counting words takes milliseconds.
/// </summary>
public sealed record StoredIndex(
    int FormatVersion,
    IndexSettings Settings,
    IReadOnlyList<StoredDocument> Documents,
    IReadOnlyList<StoredChunk> Chunks)
{
    /// <summary>Change this number whenever the shape of this file changes. An older file is then rebuilt, not misread.</summary>
    public const int CurrentFormatVersion = 1;
}
