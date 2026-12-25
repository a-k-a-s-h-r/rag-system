using System.Buffers;
using System.Text;
using LocalRag.Core.Documents;

namespace LocalRag.Core.Web;

/// <param name="Ok">True if the file may be saved.</param>
/// <param name="Error">If not Ok, a short reason that is safe to show to the user.</param>
public sealed record UploadCheck(bool Ok, string? Error)
{
    public static UploadCheck Accepted { get; } = new(true, null);
    public static UploadCheck Rejected(string error) => new(false, error);
}

/// <summary>
/// Decides whether an uploaded file may be saved into the documents folder. A pure function: no files, no web server.
/// It looks at the name, the size and the first bytes. It does not read the whole file.
/// </summary>
public static class UploadValidator
{
    public const long MaxBytes = 2 * 1024 * 1024;
    public const int MaxNameLength = 100;

    /// <summary>How many bytes from the start of the file <see cref="Check"/> needs.</summary>
    public const int BytesNeeded = 512;

    // Characters that are unsafe in a path, or not allowed in file names on Windows.
    private static readonly char[] ForbiddenInName = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    private static readonly byte[] ZipStart = [0x50, 0x4B, 0x03, 0x04];

    public static UploadCheck Check(string? fileName, long length, ReadOnlySpan<byte> start)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return UploadCheck.Rejected("The file has no name.");
        }
        if (fileName.Length > MaxNameLength)
        {
            return UploadCheck.Rejected($"The file name is longer than {MaxNameLength} characters.");
        }
        if (fileName.Any(char.IsControl))
        {
            return UploadCheck.Rejected("The file name contains control characters.");
        }
        if (fileName.IndexOfAny(ForbiddenInName) >= 0 || fileName.Contains(".."))
        {
            return UploadCheck.Rejected("The file name must not contain / \\ : * ? \" < > | or '..'.");
        }
        if (fileName.StartsWith('.') || fileName.StartsWith("~$") || fileName.EndsWith('.') || fileName.EndsWith(' ') || fileName.StartsWith(' '))
        {
            return UploadCheck.Rejected("The file name must not start with '.', '~$' or a space, or end with '.' or a space.");
        }

        var extension = Path.GetExtension(fileName);
        if (!DocumentLoader.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return UploadCheck.Rejected($"Only {string.Join(", ", DocumentLoader.SupportedExtensions)} files are accepted.");
        }

        if (length <= 0)
        {
            return UploadCheck.Rejected("The file is empty.");
        }
        if (length > MaxBytes)
        {
            return UploadCheck.Rejected($"The file is larger than {MaxBytes / (1024 * 1024)} MB.");
        }

        if (extension.Equals(".docx", StringComparison.OrdinalIgnoreCase))
        {
            if (!start.StartsWith(ZipStart))
            {
                return UploadCheck.Rejected("A .docx file must be a zip file, and this one is not.");
            }
        }
        else if (!LooksLikeUtf8Text(start, moreFollows: length > start.Length))
        {
            return UploadCheck.Rejected("A .md or .txt file must be UTF-8 text. This one looks like a binary file or uses another encoding.");
        }

        return UploadCheck.Accepted;
    }

    /// <summary>
    /// True if the bytes are valid UTF-8 and contain no zero byte. Only the start of the file is looked at, so a character
    /// that is cut off at the very end is fine when more of the file follows.
    /// </summary>
    private static bool LooksLikeUtf8Text(ReadOnlySpan<byte> start, bool moreFollows)
    {
        if (start.Contains((byte)0))
        {
            return false;
        }
        while (!start.IsEmpty)
        {
            var status = Rune.DecodeFromUtf8(start, out _, out var consumed);
            if (status == OperationStatus.Done)
            {
                start = start[consumed..];
            }
            else
            {
                return status == OperationStatus.NeedMoreData && moreFollows;
            }
        }
        return true;
    }
}
