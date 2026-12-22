using LocalRag.Core.Chunking;
using LocalRag.Core.Documents;

namespace LocalRag.Tests;

public class ChunkerTests
{
    private static LoadedDocument Doc(string text, string title = "Doc") => new("doc.md", title, text);

    private static IReadOnlyList<Chunk> Run(string text, int max = 1200, int overlap = 150, string title = "Doc") =>
        new Chunker(new ChunkerOptions { MaxChars = max, OverlapChars = overlap }).Chunk(Doc(text, title));

    private static string Paragraph(char letter, int length)
    {
        // Words of 9 letters plus a space, ending with a full stop, so it can be split at word borders.
        var words = Enumerable.Repeat(new string(letter, 9), (length + 9) / 10);
        return string.Join(" ", words)[..(length - 1)] + ".";
    }

    [Fact]
    public void Each_section_gets_its_own_chunk_with_the_full_heading_path()
    {
        var chunks = Run("# Guide\n\nIntro text.\n\n## Travel\n\n### Hotels\n\nLimit is 150.\n\n### Meals\n\nAllowance is 60.\n");

        Assert.Equal(["Guide"], chunks[0].Headings);
        Assert.Equal(["Guide", "Travel", "Hotels"], chunks[1].Headings);
        Assert.Equal("Guide > Travel > Hotels", chunks[1].HeadingPath);
        Assert.Equal(["Guide", "Travel", "Meals"], chunks[2].Headings);
        Assert.Equal(3, chunks.Count);
    }

    [Fact]
    public void A_heading_with_no_text_gets_no_chunk_but_stays_in_the_path_below_it()
    {
        var chunks = Run("# Guide\n\n## Travel\n\n### Flights\n\nBook economy.\n");

        var only = Assert.Single(chunks);
        Assert.Equal("Guide > Travel > Flights", only.HeadingPath);
        Assert.Equal("Book economy.", only.Text);
    }

    [Fact]
    public void A_new_heading_closes_the_previous_one_of_the_same_level()
    {
        var chunks = Run("# A\n\n## One\n\ntext one\n\n## Two\n\ntext two\n");

        Assert.Equal("A > One", chunks[0].HeadingPath);
        Assert.Equal("A > Two", chunks[1].HeadingPath);
    }

    [Fact]
    public void Hash_inside_a_code_block_is_not_a_heading()
    {
        var chunks = Run("# Guide\n\n```bash\n# List projects\ncurl x\n```\n");

        var only = Assert.Single(chunks);
        Assert.Contains("# List projects", only.Text);
        Assert.Equal(["Guide"], only.Headings);
    }

    [Fact]
    public void A_code_block_with_a_blank_line_stays_in_one_paragraph()
    {
        var chunks = Run("# Guide\n\n```\nline one\n\nline two\n```\n\nAfter.\n", max: 30, overlap: 0);

        Assert.Equal("```\nline one\n\nline two\n```", chunks[0].Text);
    }

    [Fact]
    public void Small_sections_are_not_merged()
    {
        var chunks = Run("# Guide\n\n## A\n\nshort\n\n## B\n\nalso short\n");

        Assert.Equal(2, chunks.Count);
        Assert.Equal("short", chunks[0].Text);
        Assert.Equal("also short", chunks[1].Text);
    }

    [Fact]
    public void Text_above_the_first_heading_has_an_empty_path()
    {
        var chunks = Run("Some intro.\n\n# Guide\n\nBody.\n");

        Assert.Empty(chunks[0].Headings);
        Assert.Equal("", chunks[0].HeadingPath);
        Assert.Equal("Some intro.", chunks[0].Text);
    }

    [Fact]
    public void Whole_paragraphs_are_packed_up_to_the_limit()
    {
        var text = $"# Guide\n\n{Paragraph('a', 400)}\n\n{Paragraph('b', 400)}\n\n{Paragraph('c', 400)}\n";

        var chunks = Run(text, max: 1000, overlap: 0);

        Assert.Equal(2, chunks.Count);
        Assert.Contains(Paragraph('a', 400), chunks[0].Text);
        Assert.Contains(Paragraph('b', 400), chunks[0].Text);
        Assert.Equal(Paragraph('c', 400), chunks[1].Text);
    }

    [Fact]
    public void The_next_chunk_of_a_section_starts_with_the_end_of_the_previous_one()
    {
        var text = $"# Guide\n\n{Paragraph('a', 600)}\n\n{Paragraph('b', 600)}\n";

        var chunks = Run(text, max: 1000, overlap: 100);

        Assert.Equal(2, chunks.Count);
        var overlap = chunks[1].Text[..chunks[1].Text.IndexOf("\n\n", StringComparison.Ordinal)];
        Assert.True(overlap.Length is > 0 and <= 100, $"overlap was {overlap.Length} characters");
        Assert.EndsWith(overlap, chunks[0].Text);
        Assert.EndsWith(Paragraph('b', 600), chunks[1].Text);
    }

    [Fact]
    public void Overlap_is_never_carried_across_a_heading()
    {
        var text = $"# Guide\n\n## A\n\n{Paragraph('a', 900)}\n\n## B\n\n{Paragraph('b', 900)}\n";

        var chunks = Run(text, max: 1000, overlap: 100);

        Assert.Equal(2, chunks.Count);
        Assert.Equal(Paragraph('b', 900), chunks[1].Text);
    }

    [Fact]
    public void A_paragraph_longer_than_the_limit_is_split_at_sentence_ends()
    {
        var sentences = Enumerable.Range(1, 12).Select(i => $"This is sentence number {i} of the long paragraph.");
        var text = "# Guide\n\n" + string.Join(" ", sentences) + "\n";

        var chunks = Run(text, max: 200, overlap: 0);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c =>
        {
            Assert.True(c.Text.Length <= 200);
            Assert.EndsWith(".", c.Text);
            Assert.StartsWith("This is sentence", c.Text);
        });
    }

    [Fact]
    public void One_sentence_longer_than_the_limit_is_cut_at_word_borders()
    {
        var text = "# Guide\n\n" + string.Join(" ", Enumerable.Repeat("word", 100)) + "\n";

        var chunks = Run(text, max: 120, overlap: 0);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 120));
        Assert.All(chunks, c => Assert.All(c.Text.Split(' '), w => Assert.Equal("word", w)));
    }

    [Fact]
    public void Text_with_no_spaces_is_cut_at_the_limit()
    {
        var chunks = Run("# Guide\n\n" + new string('x', 250) + "\n", max: 100, overlap: 0);

        Assert.Equal(3, chunks.Count);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 100));
        Assert.Equal(250, chunks.Sum(c => c.Text.Length));
    }

    [Fact]
    public void No_chunk_is_longer_than_the_limit_even_with_overlap()
    {
        var paragraphs = Enumerable.Range(0, 20).Select(i => Paragraph((char)('a' + i), 300 + i * 20));
        var text = "# Guide\n\n" + string.Join("\n\n", paragraphs) + "\n";

        var chunks = Run(text, max: 800, overlap: 150);

        Assert.All(chunks, c => Assert.True(c.Text.Length <= 800, $"chunk {c.Index} had {c.Text.Length} characters"));
    }

    [Fact]
    public void SearchText_has_the_title_and_heading_path_before_the_text()
    {
        var chunks = Run("# Expenses Guide\n\n## Travel\n\n### Hotels\n\nLimit is 150.\n", title: "Expenses Guide");

        Assert.Equal("Expenses Guide > Travel > Hotels\nLimit is 150.", chunks[0].SearchText);
    }

    [Fact]
    public void SearchText_adds_the_title_when_the_top_heading_is_different()
    {
        var chunks = Run("## Travel\n\nBook early.\n", title: "Handbook");

        Assert.Equal("Handbook > Travel\nBook early.", chunks[0].SearchText);
    }

    [Fact]
    public void Chunks_know_their_document_and_have_stable_ids()
    {
        var chunks = Run("# A\n\nx\n\n## B\n\ny\n");

        Assert.Equal(["doc.md#0", "doc.md#1"], chunks.Select(c => c.Id));
        Assert.All(chunks, c => Assert.Equal("doc.md", c.DocumentPath));
    }

    [Fact]
    public void An_empty_document_gives_no_chunks()
    {
        Assert.Empty(Run("\n"));
        Assert.Empty(Run("# Only a heading\n"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(100, -1)]
    public void Bad_options_are_rejected(int max, int overlap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Chunker(new ChunkerOptions { MaxChars = max, OverlapChars = overlap }));
    }
}
