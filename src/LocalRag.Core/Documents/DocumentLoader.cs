using System.Text;

namespace LocalRag.Core.Documents;

/// <summary>Turns .md, .txt and .docx files into <see cref="LoadedDocument"/>s. Other file types are skipped.</summary>
public static class DocumentLoader
{
    public static readonly IReadOnlyList<string> SupportedExtensions = [".md", ".txt", ".docx"];

    /// <summary>Loads every supported file under a folder, including sub-folders, in a stable order.</summary>
    /// <param name="onSkipped">Called with a message for each file that is skipped.</param>
    public static IReadOnlyList<LoadedDocument> LoadDirectory(string directory, Action<string>? onSkipped = null)
    {
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The documents folder does not exist: {directory}");
        }

        var documents = new List<LoadedDocument>();
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal);

        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (Path.GetFileName(file).StartsWith('.') || Path.GetFileName(file).StartsWith("~$"))
            {
                continue; // hidden files such as .DS_Store, and Word's temporary lock files
            }
            if (!IsSupported(file))
            {
                onSkipped?.Invoke($"Skipped {relative}: unsupported file type '{Path.GetExtension(file)}'.");
                continue;
            }
            documents.Add(LoadFile(file, relative));
        }
        return documents;
    }

    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static LoadedDocument LoadFile(string fullPath, string? relativePath = null)
    {
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        string text;
        if (extension == ".docx")
        {
            using var stream = File.OpenRead(fullPath);
            text = DocxReader.ReadText(stream);
        }
        else if (extension is ".md" or ".txt")
        {
            text = File.ReadAllText(fullPath, Encoding.UTF8); // also removes a BOM (byte order mark)
        }
        else
        {
            throw new NotSupportedException($"Unsupported file type: {extension}");
        }

        text = Normalize(text);
        var path = relativePath ?? Path.GetFileName(fullPath);
        var title = FindTitle(text, extension) ?? Path.GetFileNameWithoutExtension(fullPath);
        return new LoadedDocument(path, title, text);
    }

    /// <summary>Makes line endings "\n" and trims blank space at the end, so the same text always looks the same.</summary>
    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd() + "\n";

    /// <summary>The first "# " heading that is not inside a code block. Plain .txt files have no headings.</summary>
    private static string? FindTitle(string text, string extension)
    {
        if (extension == ".txt")
        {
            return null;
        }

        var inCodeBlock = false;
        foreach (var line in text.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```") || line.TrimStart().StartsWith("~~~"))
            {
                inCodeBlock = !inCodeBlock;
            }
            else if (!inCodeBlock && line.StartsWith("# "))
            {
                var title = line[2..].Trim();
                if (title.Length > 0)
                {
                    return title;
                }
            }
        }
        return null;
    }
}
