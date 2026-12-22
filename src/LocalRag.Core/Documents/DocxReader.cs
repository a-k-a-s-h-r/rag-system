using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LocalRag.Core.Documents;

/// <summary>
/// Reads a .docx file. A .docx is a zip file, and the text is in word/document.xml.
/// Each paragraph is a w:p element. Its style (for example "Heading1") tells us if it is a heading.
/// Limits: tables are flattened to paragraphs, and text boxes and images are ignored.
/// </summary>
public static class DocxReader
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly Regex HeadingStyle = new(@"^Heading(?<level>[1-6])$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string ReadText(Stream docx)
    {
        using var zip = new ZipArchive(docx, ZipArchiveMode.Read, leaveOpen: true);
        var entry = zip.GetEntry("word/document.xml")
            ?? throw new InvalidDataException("This is not a valid .docx file: word/document.xml is missing.");

        XDocument xml;
        using (var stream = entry.Open())
        {
            xml = XDocument.Load(stream);
        }

        var text = new StringBuilder();
        foreach (var paragraph in xml.Descendants(W + "p"))
        {
            var content = ParagraphText(paragraph).Trim();
            if (content.Length == 0)
            {
                continue;
            }

            var level = HeadingLevel(paragraph);
            if (level > 0)
            {
                text.Append(new string('#', level)).Append(' ').Append(content);
            }
            else if (paragraph.Element(W + "pPr")?.Element(W + "numPr") is not null)
            {
                text.Append("- ").Append(content);
            }
            else
            {
                text.Append(content);
            }
            text.Append("\n\n");
        }
        return text.ToString().TrimEnd() + "\n";
    }

    private static int HeadingLevel(XElement paragraph)
    {
        var style = paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value;
        if (style is null)
        {
            return 0;
        }
        if (style.Equals("Title", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }
        var match = HeadingStyle.Match(style);
        return match.Success ? int.Parse(match.Groups["level"].Value) : 0;
    }

    private static string ParagraphText(XElement paragraph)
    {
        var text = new StringBuilder();
        foreach (var element in paragraph.Descendants())
        {
            if (element.Name == W + "t")
            {
                text.Append(element.Value);
            }
            else if (element.Name == W + "tab")
            {
                text.Append('\t');
            }
            else if (element.Name == W + "br")
            {
                text.Append('\n');
            }
        }
        return text.ToString();
    }
}
