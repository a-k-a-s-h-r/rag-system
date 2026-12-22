namespace LocalRag.Core.Documents;

/// <summary>Small helpers shared by the loader and the chunker, so the code block rule lives in one place.</summary>
internal static class MarkdownLines
{
    /// <summary>True for a line that opens or closes a code block ("```" or "~~~").</summary>
    public static bool IsFence(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("```") || trimmed.StartsWith("~~~");
    }
}
