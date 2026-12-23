using System.Security.Cryptography;
using LocalRag.Core.Chunking;
using LocalRag.Core.Documents;
using LocalRag.Core.Search;

namespace LocalRag.Core.Storage;

/// <summary>Where the opened index came from.</summary>
public enum IndexSource
{
    /// <summary>Everything came from the saved file. The embedding model was not used.</summary>
    Loaded,

    /// <summary>
    /// Documents that did not change were taken from the saved file. New and changed documents were embedded,
    /// deleted documents were dropped, and the result was saved.
    /// </summary>
    Updated,

    /// <summary>Nothing from the saved file could be used. Everything was embedded and then saved.</summary>
    Rebuilt,
}

/// <param name="Index">The vector index, ready to search.</param>
/// <param name="Source">Loaded from the file, updated, or rebuilt.</param>
/// <param name="Reason">What happened, in plain words, for a log line.</param>
public sealed record OpenedIndex(VectorIndex Index, IndexSource Source, string Reason)
{
    public IReadOnlyList<Chunk> Chunks => Index.Chunks;
}

/// <summary>
/// Opens the index with as little work as possible.
/// If the saved file was made with the same settings, each document is handled on its own:
/// same path and same hash means its saved chunks and vectors are reused,
/// a new or changed document is chunked and embedded, and a deleted document is dropped.
/// If the file is missing, damaged or made with other settings, everything is embedded again.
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
        var restartReason = WhyNothingCanBeReused(saved, problem);
        var reusable = restartReason is null ? saved : null;

        // 1. Sort every current document into: unchanged, changed or new. Whatever is left in the saved file was deleted.
        var savedHashes = reusable?.Documents.ToDictionary(d => d.Path, d => d.Hash) ?? [];
        var savedChunks = (reusable?.Chunks ?? []).ToLookup(c => c.DocumentPath);
        var unchanged = new HashSet<string>();
        var changed = new List<string>();
        var added = new List<string>();
        foreach (var document in current)
        {
            if (!savedHashes.TryGetValue(document.Path, out var savedHash))
            {
                added.Add(document.Path);
            }
            else if (savedHash == document.Hash)
            {
                unchanged.Add(document.Path);
            }
            else
            {
                changed.Add(document.Path);
            }
        }
        var removed = savedHashes.Keys.Except(current.Select(d => d.Path)).ToList();

        // 2. Only the new and changed documents go to the embedding model.
        var freshChunks = documents.Where(d => !unchanged.Contains(d.Path)).SelectMany(chunker.Chunk).ToList();
        var freshVectors = freshChunks.Count == 0
            ? []
            : (await VectorIndex.BuildAsync(freshChunks, embedder, cancellationToken: cancellationToken)).Vectors;
        var fresh = freshChunks.Select((chunk, i) => (Chunk: chunk, Vector: freshVectors[i])).ToLookup(x => x.Chunk.DocumentPath);

        // 3. Put everything together in document order, so the chunk order does not depend on what was reused.
        var chunks = new List<Chunk>();
        var vectors = new List<float[]>();
        foreach (var document in current)
        {
            if (unchanged.Contains(document.Path))
            {
                foreach (var stored in savedChunks[document.Path])
                {
                    chunks.Add(ToChunk(stored));
                    vectors.Add(stored.Vector);
                }
            }
            else
            {
                foreach (var (chunk, vector) in fresh[document.Path])
                {
                    chunks.Add(chunk);
                    vectors.Add(vector);
                }
            }
        }
        var index = VectorIndex.FromVectors(chunks, vectors, embedder);

        if (reusable is null)
        {
            TrySave(index, current, log);
            return new OpenedIndex(index, IndexSource.Rebuilt, restartReason!);
        }
        if (changed.Count == 0 && added.Count == 0 && removed.Count == 0)
        {
            return new OpenedIndex(index, IndexSource.Loaded, "saved index is up to date");
        }

        TrySave(index, current, log);
        return new OpenedIndex(index, IndexSource.Updated, Describe(changed.Count, added.Count, removed.Count, unchanged.Count));
    }

    /// <summary>Returns null if the saved file can be used as a starting point, otherwise the reason it cannot.</summary>
    private string? WhyNothingCanBeReused(StoredIndex? saved, string? problem)
    {
        if (saved is null)
        {
            return problem ?? "no saved index";
        }

        var differences = saved.Settings.Differences(settings);
        return differences.Count > 0 ? $"{string.Join(" and ", differences)} changed" : null;
    }

    private static string Describe(int changed, int added, int removed, int unchanged)
    {
        var parts = new List<string>();
        if (changed > 0) parts.Add($"{changed} changed");
        if (added > 0) parts.Add($"{added} added");
        if (removed > 0) parts.Add($"{removed} removed");
        return $"{string.Join(", ", parts)}; {unchanged} unchanged and reused";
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
