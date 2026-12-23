using System.Security.Cryptography;
using LocalRag.Core.Chunking;
using LocalRag.Core.Documents;
using LocalRag.Core.Search;

namespace LocalRag.Core.Storage;

/// <summary>Where the opened index came from.</summary>
public enum IndexSource
{
    /// <summary>Read from the saved file. The embedding model was not used.</summary>
    Loaded,

    /// <summary>Built from the documents with the embedding model, and then saved.</summary>
    Rebuilt,
}

/// <param name="Index">The vector index, ready to search.</param>
/// <param name="Source">Loaded from the file, or rebuilt.</param>
/// <param name="Reason">Why it was loaded or rebuilt, in plain words, for a log line.</param>
public sealed record OpenedIndex(VectorIndex Index, IndexSource Source, string Reason)
{
    public IReadOnlyList<Chunk> Chunks => Index.Chunks;
}

/// <summary>
/// Opens the index: uses the saved file when it is still correct, and builds a new one when it is not.
/// The saved file is correct only if the settings are the same and every document file is unchanged.
/// (In this first version, any change rebuilds everything. Updating only the changed documents comes next.)
/// </summary>
public sealed class IndexBuilder(IEmbeddingModel embedder, IndexSettings settings, IndexStore store, Chunker chunker)
{
    public async Task<OpenedIndex> OpenAsync(
        string documentsDirectory,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var documents = DocumentLoader.LoadDirectory(documentsDirectory, log);
        var current = documents.Select(d => new StoredDocument(d.Path, HashFile(documentsDirectory, d.Path))).ToList();

        var saved = store.TryLoad(out var problem);
        var reason = WhyNotUsable(saved, problem, current);
        if (reason is null)
        {
            var chunks = saved!.Chunks.Select(ToChunk).ToList();
            var vectors = saved.Chunks.Select(c => c.Vector).ToList();
            return new OpenedIndex(VectorIndex.FromVectors(chunks, vectors, embedder), IndexSource.Loaded,
                "saved index is up to date");
        }

        var allChunks = documents.SelectMany(chunker.Chunk).ToList();
        var index = await VectorIndex.BuildAsync(allChunks, embedder, cancellationToken: cancellationToken);
        TrySave(index, current, log);
        return new OpenedIndex(index, IndexSource.Rebuilt, reason);
    }

    /// <summary>Returns null if the saved index can be used, otherwise the reason it cannot.</summary>
    private string? WhyNotUsable(StoredIndex? saved, string? problem, IReadOnlyList<StoredDocument> current)
    {
        if (saved is null)
        {
            return problem ?? "no saved index";
        }

        var differences = saved.Settings.Differences(settings);
        if (differences.Count > 0)
        {
            return $"{string.Join(" and ", differences)} changed";
        }

        if (!saved.Documents.SequenceEqual(current))
        {
            return "documents changed";
        }
        return null;
    }

    private void TrySave(VectorIndex index, IReadOnlyList<StoredDocument> documents, Action<string>? log)
    {
        var stored = new StoredIndex(
            StoredIndex.CurrentFormatVersion,
            settings,
            documents,
            index.Chunks.Select((c, i) => new StoredChunk(
                c.DocumentPath, c.DocumentTitle, c.Headings.ToArray(), c.Index, c.Text, index.Vectors[i])).ToList());
        try
        {
            store.Save(stored);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The index in memory is fine. Only the next start will be slower.
            log?.Invoke($"Could not save the index to {store.Path}: {ex.Message}");
        }
    }

    private static Chunk ToChunk(StoredChunk c) => new(c.DocumentPath, c.DocumentTitle, c.Headings, c.Index, c.Text);

    private static string HashFile(string directory, string relativePath) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, relativePath))));
}
