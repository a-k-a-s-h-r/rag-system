using System.IO.Compression;
using System.Text;
using LocalRag.Core.Documents;

namespace LocalRag.Tests;

public sealed class DocumentLoaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "localrag-tests-" + Guid.NewGuid().ToString("N"));

    public DocumentLoaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string WriteDocx(string name, params (string? Style, string Text, bool Bullet)[] paragraphs)
    {
        var body = new StringBuilder();
        foreach (var (style, text, bullet) in paragraphs)
        {
            body.Append("<w:p>");
            if (style is not null || bullet)
            {
                body.Append("<w:pPr>");
                if (style is not null) body.Append($"<w:pStyle w:val=\"{style}\"/>");
                if (bullet) body.Append("<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>");
                body.Append("</w:pPr>");
            }
            body.Append($"<w:r><w:t>{text}</w:t></w:r></w:p>");
        }
        var xml = $"""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}</w:body></w:document>""";

        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("word/document.xml");
        using var writer = new StreamWriter(entry.Open());
        writer.Write(xml);
        return path;
    }

    [Fact]
    public void Markdown_keeps_headings_and_uses_first_heading_as_title()
    {
        var path = Write("a.md", "# Expenses\n\n## Travel\n\nBook early.\n");

        var doc = DocumentLoader.LoadFile(path);

        Assert.Equal("Expenses", doc.Title);
        Assert.Equal("# Expenses\n\n## Travel\n\nBook early.\n", doc.Text);
        Assert.Equal("a.md", doc.Path);
    }

    [Fact]
    public void Hash_inside_a_code_block_is_not_a_title()
    {
        var path = Write("api.md", "Intro\n\n```bash\n# List projects\ncurl x\n```\n\n# Real Title\n");

        var doc = DocumentLoader.LoadFile(path);

        Assert.Equal("Real Title", doc.Title);
    }

    [Fact]
    public void Markdown_without_a_heading_uses_the_file_name_as_title()
    {
        var path = Write("notes.md", "Just a paragraph.\n");

        Assert.Equal("notes", DocumentLoader.LoadFile(path).Title);
    }

    [Fact]
    public void Text_file_is_one_section_titled_by_file_name()
    {
        var path = Write("readme.txt", "# not a heading in a txt file\nHello\n");

        var doc = DocumentLoader.LoadFile(path);

        Assert.Equal("readme", doc.Title);
        Assert.Contains("Hello", doc.Text);
    }

    [Fact]
    public void Windows_line_endings_become_newlines()
    {
        var path = Write("w.txt", "one\r\ntwo\r\n\r\n");

        Assert.Equal("one\ntwo\n", DocumentLoader.LoadFile(path).Text);
    }

    [Fact]
    public void Docx_headings_become_markdown_headings()
    {
        var path = WriteDocx("h.docx",
            ("Heading1", "Security Basics", false),
            (null, "Follow these rules.", false),
            ("Heading2", "Passwords", false),
            (null, "Lock your laptop.", true));

        var doc = DocumentLoader.LoadFile(path);

        Assert.Equal("Security Basics", doc.Title);
        Assert.Equal("# Security Basics\n\nFollow these rules.\n\n## Passwords\n\n- Lock your laptop.\n", doc.Text);
    }

    [Fact]
    public void Docx_empty_paragraphs_are_dropped()
    {
        var path = WriteDocx("e.docx", (null, "First", false), (null, "  ", false), (null, "Second", false));

        Assert.Equal("First\n\nSecond\n", DocumentLoader.LoadFile(path).Text);
    }

    [Fact]
    public void Docx_without_document_xml_gives_a_clear_error()
    {
        var path = Path.Combine(_dir, "bad.docx");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            zip.CreateEntry("other.txt");
        }

        var ex = Assert.Throws<InvalidDataException>(() => DocumentLoader.LoadFile(path));

        Assert.Contains("word/document.xml", ex.Message);
    }

    [Fact]
    public void Directory_load_finds_supported_files_in_subfolders_and_skips_the_rest()
    {
        Write("b.md", "# B\n");
        Write("sub/a.txt", "A\n");
        Write("image.png", "not text");
        Write(".DS_Store", "junk");
        var skipped = new List<string>();

        var docs = DocumentLoader.LoadDirectory(_dir, skipped.Add);

        Assert.Equal(["b.md", "sub/a.txt"], docs.Select(d => d.Path));
        Assert.Single(skipped);
        Assert.Contains("image.png", skipped[0]);
    }

    [Fact]
    public void Missing_directory_gives_a_clear_error()
    {
        Assert.Throws<DirectoryNotFoundException>(() => DocumentLoader.LoadDirectory(Path.Combine(_dir, "nope")));
    }
}
