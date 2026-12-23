using LocalRag.Core.Chunking;
using LocalRag.Core.Search;

namespace LocalRag.Tests;

public class KeywordSearchTests
{
    private static Chunk MakeChunk(int index, string heading, string text) =>
        new("doc.md", "Doc", ["Doc", heading], index, text);

    // A chunk whose only label word is the title "x", so word counts are easy to work out by hand.
    private static Chunk Plain(int index, string text) => new("doc.md", "x", [], index, text);

    private static readonly Chunk[] Chunks =
    [
        MakeChunk(0, "Errors", "ERR-4010 means a bad key. ERR-4291 means rate limit exceeded. ERR-5031 means try again."),
        MakeChunk(1, "Outage", "Symptom: the API returns error code ERR-5031 and requests wait a long time."),
        MakeChunk(2, "Hotels", "The hotel limit is 150 euros per night."),
    ];

    // ---- Tokenizer ----

    [Fact]
    public void Tokenizer_makes_words_lower_case()
    {
        Assert.Equal(["hotel", "limit"], Tokenizer.Tokenize("Hotel LIMIT"));
    }

    [Fact]
    public void Tokenizer_keeps_an_error_code_as_one_word()
    {
        Assert.Equal(["code", "err-4291"], Tokenizer.Tokenize("The code ERR-4291."));
    }

    [Fact]
    public void Tokenizer_keeps_underscores_inside_a_word()
    {
        Assert.Equal(["max_retries"], Tokenizer.Tokenize("MAX_RETRIES"));
    }

    [Fact]
    public void Tokenizer_does_not_keep_a_dash_at_the_edge_of_a_word()
    {
        Assert.Equal(["limit", "euros"], Tokenizer.Tokenize("- limit - euros -"));
    }

    [Fact]
    public void Tokenizer_drops_punctuation_and_stop_words()
    {
        Assert.Equal(["hotel", "limit"], Tokenizer.Tokenize("What is the hotel limit?"));
    }

    [Fact]
    public void Tokenizer_keeps_letters_of_other_languages()
    {
        Assert.Equal(["café", "größe"], Tokenizer.Tokenize("Café, Größe!"));
    }

    [Fact]
    public void Tokenizer_gives_nothing_for_empty_text_or_only_stop_words()
    {
        Assert.Empty(Tokenizer.Tokenize(""));
        Assert.Empty(Tokenizer.Tokenize("the of and"));
    }

    // ---- Bm25Index ----

    [Fact]
    public void An_error_code_finds_the_chunk_that_contains_it_first()
    {
        var index = new Bm25Index(Chunks);

        var hits = index.Search("ERR-4291");

        Assert.Single(hits);
        Assert.Equal(0, hits[0].Chunk.Index);
        Assert.Equal(1, hits[0].Rank);
    }

    [Fact]
    public void A_different_error_code_does_not_match()
    {
        var index = new Bm25Index(Chunks);

        var hits = index.Search("ERR-5031");

        Assert.Equal(2, hits.Count); // both chunks that contain ERR-5031, and not the hotel chunk
        Assert.DoesNotContain(hits, h => h.Chunk.Index == 2);
    }

    [Fact]
    public void The_score_matches_the_formula_worked_out_by_hand()
    {
        // N = 2 chunks. "apple" is in 1 of them, so IDF = ln(1 + (2 - 1 + 0.5) / (1 + 0.5)) = ln 2.
        // Chunk A has the words "x apple" (length 2), chunk B has "x banana banana" (length 3). Average length 2.5.
        // Score of A = ln 2 * 1 * (1.2 + 1) / (1 + 1.2 * (1 - 0.75 + 0.75 * 2 / 2.5)) = 0.7549
        var index = new Bm25Index([Plain(0, "apple"), Plain(1, "banana banana")]);

        var hits = index.Search("apple");

        Assert.Single(hits);
        Assert.Equal(0.7549, hits[0].Score, 3);
    }

    [Fact]
    public void A_rare_word_scores_higher_than_a_common_word()
    {
        var chunks = new[]
        {
            Plain(0, "common rare"),
            Plain(1, "common"),
            Plain(2, "common"),
            Plain(3, "common"),
        };
        var index = new Bm25Index(chunks);

        var rare = index.Search("rare")[0].Score;
        var common = index.Search("common")[0].Score;

        Assert.True(rare > common, $"rare {rare} should beat common {common}");
    }

    [Fact]
    public void More_repeats_score_higher_but_not_in_proportion()
    {
        // Same length chunks, so only the number of repeats differs.
        var chunks = new[]
        {
            Plain(0, "refund filler filler"),
            Plain(1, "refund refund refund"),
            Plain(2, "other filler filler"),
        };
        var index = new Bm25Index(chunks);

        var hits = index.Search("refund");
        var once = hits.Single(h => h.Chunk.Index == 0).Score;
        var threeTimes = hits.Single(h => h.Chunk.Index == 1).Score;

        Assert.Equal(1, hits[0].Chunk.Index);
        Assert.True(threeTimes > once);
        Assert.True(threeTimes < 3 * once, "three repeats must not give three times the score");
    }

    [Fact]
    public void A_shorter_chunk_scores_higher_for_the_same_word()
    {
        var chunks = new[]
        {
            Plain(0, "refund " + string.Join(' ', Enumerable.Repeat("filler", 40))),
            Plain(1, "refund"),
        };
        var index = new Bm25Index(chunks);

        var hits = index.Search("refund");

        Assert.Equal(1, hits[0].Chunk.Index);
        Assert.Equal(0, hits[1].Chunk.Index);
    }

    [Fact]
    public void Length_does_not_matter_when_b_is_zero()
    {
        var chunks = new[]
        {
            Plain(0, "refund " + string.Join(' ', Enumerable.Repeat("filler", 40))),
            Plain(1, "refund"),
        };
        var index = new Bm25Index(chunks, b: 0);

        var hits = index.Search("refund");

        Assert.Equal(hits[0].Score, hits[1].Score, 6);
    }

    [Fact]
    public void A_word_in_the_heading_can_be_found()
    {
        var index = new Bm25Index(Chunks);

        var hits = index.Search("hotels");

        Assert.Equal(2, hits[0].Chunk.Index);
    }

    [Fact]
    public void A_question_with_no_matching_word_gives_no_results()
    {
        var index = new Bm25Index(Chunks);

        Assert.Empty(index.Search("pizza recipe"));
    }

    [Fact]
    public void A_question_with_only_stop_words_gives_no_results()
    {
        var index = new Bm25Index(Chunks);

        Assert.Empty(index.Search("what is the"));
    }

    [Fact]
    public void An_empty_index_gives_no_results()
    {
        var index = new Bm25Index([]);

        Assert.Equal(0, index.Count);
        Assert.Empty(index.Search("anything"));
    }

    [Fact]
    public void Repeating_a_word_in_the_question_does_not_change_the_order()
    {
        var index = new Bm25Index(Chunks);

        var once = index.Search("ERR-5031 hotel");
        var repeated = index.Search("ERR-5031 ERR-5031 ERR-5031 hotel");

        Assert.Equal(once.Select(h => h.Chunk.Index), repeated.Select(h => h.Chunk.Index));
        Assert.Equal(once.Select(h => h.Score), repeated.Select(h => h.Score));
    }

    [Fact]
    public void TopK_limits_the_results_and_ranks_start_at_one()
    {
        var index = new Bm25Index(Chunks);

        var hits = index.Search("ERR-5031", topK: 1);

        Assert.Single(hits);
        Assert.Equal(1, hits[0].Rank);
    }

    [Fact]
    public void Equal_scores_keep_document_order()
    {
        var chunks = new[] { Plain(0, "refund"), Plain(1, "refund"), Plain(2, "refund") };
        var index = new Bm25Index(chunks);

        var hits = index.Search("refund");

        Assert.Equal([0, 1, 2], hits.Select(h => h.Chunk.Index));
    }

    [Fact]
    public void A_word_in_every_chunk_still_gets_a_score_above_zero()
    {
        var index = new Bm25Index([Plain(0, "refund"), Plain(1, "refund")]);

        var hits = index.Search("refund");

        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.True(h.Score > 0));
    }

    [Fact]
    public void A_topK_below_one_is_rejected()
    {
        var index = new Bm25Index(Chunks);

        Assert.Throws<ArgumentOutOfRangeException>(() => index.Search("hotel", topK: 0));
    }

    [Fact]
    public void Settings_out_of_range_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Bm25Index(Chunks, k1: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Bm25Index(Chunks, b: 1.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Bm25Index(Chunks, b: -0.1));
    }
}
