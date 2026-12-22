using System.Text;
using System.Text.RegularExpressions;
using LocalRag.Core.Documents;

namespace LocalRag.Core.Chunking;

/// <summary>
/// Cuts a document into chunks:
/// 1. Split at headings, so a chunk never mixes two sections. A "#" inside a code block is not a heading.
/// 2. Inside a section, pack whole paragraphs up to MaxChars. A paragraph that is too long is split at sentence ends.
/// 3. When a section needs more than one chunk, repeat the last OverlapChars of a chunk at the start of the next one.
/// A heading with no text of its own gets no chunk. Its name stays in the heading path of the chunks below it.
/// </summary>
public sealed partial class Chunker
{
    private readonly ChunkerOptions _options;

    public Chunker(ChunkerOptions? options = null)
    {
        _options = options ?? new ChunkerOptions();
        if (_options.MaxChars < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxChars must be at least 1.");
        }
        if (_options.OverlapChars < 0 || _options.OverlapChars >= _options.MaxChars)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "OverlapChars must be at least 0 and smaller than MaxChars.");
        }
    }

    public IReadOnlyList<Chunk> Chunk(LoadedDocument document)
    {
        var chunks = new List<Chunk>();
        foreach (var section in SplitIntoSections(document.Text))
        {
            var paragraphs = SplitIntoParagraphs(section.Lines);
            foreach (var text in Pack(paragraphs))
            {
                chunks.Add(new Chunk(document.Path, document.Title, section.Headings, chunks.Count, text));
            }
        }
        return chunks;
    }

    // ---- Step 1: sections ----

    private sealed record Section(IReadOnlyList<string> Headings, List<string> Lines);

    private static List<Section> SplitIntoSections(string text)
    {
        var sections = new List<Section>();
        var open = new List<(int Level, string Title)>(); // the headings we are inside right now
        var current = new Section([], []);
        sections.Add(current);
        var inCodeBlock = false;

        foreach (var line in text.Split('\n'))
        {
            if (MarkdownLines.IsFence(line))
            {
                inCodeBlock = !inCodeBlock;
                current.Lines.Add(line);
            }
            else if (!inCodeBlock && TryParseHeading(line, out var level, out var title))
            {
                open.RemoveAll(h => h.Level >= level); // a new "##" ends the previous "##" and everything below it
                open.Add((level, title));
                current = new Section(open.Select(h => h.Title).ToList(), []);
                sections.Add(current);
            }
            else
            {
                current.Lines.Add(line);
            }
        }
        return sections;
    }

    private static bool TryParseHeading(string line, out int level, out string title)
    {
        var match = HeadingLine().Match(line);
        level = match.Success ? match.Groups[1].Length : 0;
        title = match.Success ? match.Groups[2].Value.Trim() : "";
        return match.Success && title.Length > 0;
    }

    [GeneratedRegex(@"^(#{1,6})[ \t]+(.+?)[ \t]*$")]
    private static partial Regex HeadingLine();

    // ---- Step 2: paragraphs ----

    /// <summary>A paragraph ends at a blank line. A code block stays in one piece, even if it has blank lines inside.</summary>
    private static List<string> SplitIntoParagraphs(List<string> lines)
    {
        var paragraphs = new List<string>();
        var current = new List<string>();
        var inCodeBlock = false;

        void EndParagraph()
        {
            var text = string.Join("\n", current).Trim();
            if (text.Length > 0)
            {
                paragraphs.Add(text);
            }
            current.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (MarkdownLines.IsFence(line))
            {
                inCodeBlock = !inCodeBlock;
            }
            if (line.Length == 0 && !inCodeBlock)
            {
                EndParagraph();
            }
            else
            {
                current.Add(line);
            }
        }
        EndParagraph();
        return paragraphs;
    }

    // ---- Step 3: packing, long paragraphs and overlap ----

    private IEnumerable<string> Pack(List<string> paragraphs)
    {
        var current = new StringBuilder();
        var previous = "";

        foreach (var unit in paragraphs.SelectMany(SplitLong))
        {
            if (current.Length == 0)
            {
                current.Append(unit);
            }
            else if (current.Length + 2 + unit.Length <= _options.MaxChars)
            {
                current.Append("\n\n").Append(unit);
            }
            else
            {
                previous = current.ToString();
                yield return previous;

                var overlap = Tail(previous);
                current.Clear();
                var withOverlap = overlap.Length > 0 ? overlap + "\n\n" + unit : unit;
                current.Append(withOverlap.Length <= _options.MaxChars ? withOverlap : unit);
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    /// <summary>The end of a chunk, starting at a whole word, to repeat at the start of the next chunk.</summary>
    private string Tail(string chunk)
    {
        if (_options.OverlapChars == 0 || chunk.Length <= _options.OverlapChars)
        {
            return "";
        }
        var tail = chunk[^_options.OverlapChars..];
        var firstSpace = tail.IndexOfAny([' ', '\n', '\t']);
        return (firstSpace >= 0 ? tail[(firstSpace + 1)..] : tail).Trim();
    }

    /// <summary>
    /// A paragraph that fits is returned as it is. A longer one is split at sentence ends (or line ends, for code),
    /// and a single piece that is still too long is cut at a word boundary, or anywhere if it has no spaces.
    /// </summary>
    private IEnumerable<string> SplitLong(string paragraph)
    {
        if (paragraph.Length <= _options.MaxChars)
        {
            yield return paragraph;
            yield break;
        }

        var separator = paragraph.Contains('\n') ? "\n" : " ";
        var current = new StringBuilder();
        foreach (var sentence in SentenceEnd().Split(paragraph).Where(s => s.Length > 0))
        {
            foreach (var piece in CutToFit(sentence))
            {
                if (current.Length > 0 && current.Length + separator.Length + piece.Length > _options.MaxChars)
                {
                    yield return current.ToString();
                    current.Clear();
                }
                if (current.Length > 0)
                {
                    current.Append(separator);
                }
                current.Append(piece);
            }
        }
        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    private IEnumerable<string> CutToFit(string text)
    {
        while (text.Length > _options.MaxChars)
        {
            var cut = text.LastIndexOf(' ', _options.MaxChars);
            if (cut <= 0)
            {
                cut = _options.MaxChars;
            }
            yield return text[..cut].TrimEnd();
            text = text[cut..].TrimStart();
        }
        if (text.Length > 0)
        {
            yield return text;
        }
    }

    [GeneratedRegex(@"(?<=[.!?])\s+|\n")]
    private static partial Regex SentenceEnd();
}
