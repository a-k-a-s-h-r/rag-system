using System.Text.Json;

namespace LocalRag.Core.Storage;

/// <summary>
/// Reads and writes the index file. The only job of this class is the file, so a database could replace it later.
/// </summary>
public sealed class IndexStore(string path)
{
    public string Path { get; } = path;

    private string TempPath => Path + ".tmp";

    /// <summary>
    /// Writes the index so that a crash can never leave a half-written index file:
    /// it writes everything to a temporary file next to the real one, and only when that is complete
    /// does it swap it in. The swap is a rename, which replaces the old file in one step.
    /// If anything fails before the swap, the old index file is untouched.
    /// </summary>
    public void Save(StoredIndex index)
    {
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            using (var stream = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, index);
                stream.Flush(flushToDisk: true); // really on the disk, not only in the operating system's cache
            }
            File.Move(TempPath, Path, overwrite: true);
        }
        catch
        {
            TryDelete(TempPath);
            throw;
        }
    }

    /// <summary>
    /// Reads the index file. Returns null if there is no usable index. <paramref name="problem"/> is then null
    /// when the file simply does not exist, and a short message when it exists but cannot be used.
    /// </summary>
    public StoredIndex? TryLoad(out string? problem)
    {
        problem = null;
        if (!File.Exists(Path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(Path);
            var index = JsonSerializer.Deserialize<StoredIndex>(stream);
            problem = Check(index);
            return problem is null ? index : null;
        }
        catch (JsonException ex)
        {
            problem = $"the index file is damaged ({ex.Message})";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = $"the index file cannot be read ({ex.Message})";
            return null;
        }
    }

    private static string? Check(StoredIndex? index)
    {
        if (index is null || index.Settings is null || index.Documents is null || index.Chunks is null)
        {
            return "the index file is damaged (missing parts)";
        }
        if (index.FormatVersion != StoredIndex.CurrentFormatVersion)
        {
            return $"the index file has format version {index.FormatVersion}, this program uses {StoredIndex.CurrentFormatVersion}";
        }
        if (index.Chunks.Any(c => c is null || c.Vector is null || c.Vector.Length == 0 || c.Headings is null || c.Text is null))
        {
            return "the index file is damaged (a chunk is incomplete)";
        }
        if (index.Chunks.Count > 0 && index.Chunks.Any(c => c.Vector.Length != index.Chunks[0].Vector.Length))
        {
            return "the index file is damaged (vectors of different lengths)";
        }
        return null;
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
            // Nothing more to do. A leftover temporary file is overwritten by the next save.
        }
    }
}
