namespace LocalRag.Core.Documents;

/// <summary>
/// One file turned into plain text. Headings are kept as Markdown lines ("# ", "## ", ...),
/// so the chunker in Step 3 can split at them.
/// </summary>
/// <param name="Path">Path relative to the documents folder, with "/" separators. Used for citations and, later, file hashing.</param>
/// <param name="Title">The first top-level heading, or the file name without its extension.</param>
/// <param name="Text">The whole document as plain text. Lines end with "\n".</param>
public sealed record LoadedDocument(string Path, string Title, string Text);
