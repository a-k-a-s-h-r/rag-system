using LocalRag.Core.Chunking;
using LocalRag.Core.Search;

namespace LocalRag.Tests;

public class HybridSearchTests
{
    private static SearchHit Hit(string path, int index, int rank) =>
        new(new Chunk(path, "Title", [], index, "text"), 0f, rank);

    // ---- RankFusion ----

    [Fact]
    public void A_chunk_in_both_lists_gets_points_from_both()
    {
        // vector rank 1 and keyword rank 2: 1/61 + 1/62
        var hits = RankFusion.Fuse([Hit("a.md", 0, 1)], [Hit("z.md", 9, 1), Hit("a.md", 0, 2)]);

        var both = hits.Single(h => h.Chunk.Id == "a.md#0");
        Assert.Equal(1.0 / 61 + 1.0 / 62, both.Score, 10);
        Assert.Equal(1, both.VectorRank);
        Assert.Equal(2, both.KeywordRank);
    }

    [Fact]
    public void A_chunk_in_one_list_has_no_rank_in_the_other()
    {
        var hits = RankFusion.Fuse([Hit("a.md", 0, 1)], [Hit("b.md", 0, 1)]);

        var vectorOnly = hits.Single(h => h.Chunk.Id == "a.md#0");
        var keywordOnly = hits.Single(h => h.Chunk.Id == "b.md#0");
        Assert.Equal(1, vectorOnly.VectorRank);
        Assert.Null(vectorOnly.KeywordRank);
        Assert.Null(keywordOnly.VectorRank);
        Assert.Equal(1, keywordOnly.KeywordRank);
        Assert.Equal(1.0 / 61, vectorOnly.Score, 10);
    }

    [Fact]
    public void The_exact_term_search_corrects_the_vector_search()
    {
        // The real run for ERR-4291: vector put the wrong chunk first and the right chunk second.
        // Keyword search only knew the right chunk.
        var wrong = Hit("incident-response.md", 3, 1);
        var right = Hit("api-guide.md", 5, 2);
        var keywordRight = Hit("api-guide.md", 5, 1);

        var hits = RankFusion.Fuse([wrong, right], [keywordRight]);

        Assert.Equal("api-guide.md#5", hits[0].Chunk.Id);
        Assert.Equal(1.0 / 62 + 1.0 / 61, hits[0].Score, 10);
        Assert.Equal("incident-response.md#3", hits[1].Chunk.Id);
        Assert.Equal(1.0 / 61, hits[1].Score, 10);
    }

    [Fact]
    public void Agreement_of_both_lists_beats_a_single_first_place()
    {
        // X is first in the vector list only. Y is fifth in both lists. With k = 60, Y has 2/65 and X has 1/61.
        var vector = new[] { Hit("x.md", 0, 1), Hit("f1.md", 0, 2), Hit("f2.md", 0, 3), Hit("f3.md", 0, 4), Hit("y.md", 0, 5) };
        var keyword = new[] { Hit("g1.md", 0, 1), Hit("g2.md", 0, 2), Hit("g3.md", 0, 3), Hit("g4.md", 0, 4), Hit("y.md", 0, 5) };

        var hits = RankFusion.Fuse(vector, keyword, topK: 20);

        Assert.Equal("y.md#0", hits[0].Chunk.Id);
        Assert.Equal(2.0 / 65, hits[0].Score, 10);
    }

    [Fact]
    public void A_small_k_lets_a_single_first_place_win_over_agreement()
    {
        var vector = new[] { Hit("x.md", 0, 1), Hit("f1.md", 0, 2), Hit("f2.md", 0, 3), Hit("f3.md", 0, 4), Hit("y.md", 0, 5) };
        var keyword = new[] { Hit("g1.md", 0, 1), Hit("g2.md", 0, 2), Hit("g3.md", 0, 3), Hit("g4.md", 0, 4), Hit("y.md", 0, 5) };

        var hits = RankFusion.Fuse(vector, keyword, topK: 20, k: 0);

        var x = hits.Single(h => h.Chunk.Id == "x.md#0").Score;
        var y = hits.Single(h => h.Chunk.Id == "y.md#0").Score;
        Assert.Equal(1.0, x, 10);
        Assert.Equal(0.4, y, 10);
        Assert.True(x > y);
    }

    [Fact]
    public void The_scores_of_the_input_lists_are_ignored()
    {
        var bigScore = new SearchHit(new Chunk("a.md", "T", [], 0, "t"), 999f, 2);
        var smallScore = new SearchHit(new Chunk("b.md", "T", [], 0, "t"), 0.001f, 1);

        var hits = RankFusion.Fuse([bigScore, smallScore], []);

        Assert.Equal("b.md#0", hits[0].Chunk.Id); // rank 1 wins, whatever the score says
    }

    [Fact]
    public void Ranks_in_the_result_start_at_one_and_topK_limits_the_list()
    {
        var vector = new[] { Hit("a.md", 0, 1), Hit("b.md", 0, 2), Hit("c.md", 0, 3) };

        var hits = RankFusion.Fuse(vector, [], topK: 2);

        Assert.Equal([1, 2], hits.Select(h => h.Rank));
        Assert.Equal(["a.md#0", "b.md#0"], hits.Select(h => h.Chunk.Id));
    }

    [Fact]
    public void Equal_scores_are_ordered_by_document_path_then_index()
    {
        // Three chunks with the same single rank 1 in different lists: all score 1/61.
        var hits = RankFusion.Fuse([Hit("b.md", 2, 1)], [Hit("b.md", 1, 1)], topK: 10);
        var more = RankFusion.Fuse([Hit("b.md", 2, 1)], [Hit("a.md", 7, 1)], topK: 10);

        Assert.Equal(["b.md#1", "b.md#2"], hits.Select(h => h.Chunk.Id));
        Assert.Equal(["a.md#7", "b.md#2"], more.Select(h => h.Chunk.Id));
    }

    [Fact]
    public void When_one_list_is_empty_the_other_list_is_used_alone()
    {
        var keyword = new[] { Hit("a.md", 0, 1), Hit("b.md", 0, 2) };

        var hits = RankFusion.Fuse([], keyword);

        Assert.Equal(["a.md#0", "b.md#0"], hits.Select(h => h.Chunk.Id));
        Assert.All(hits, h => Assert.Null(h.VectorRank));
    }

    [Fact]
    public void Two_empty_lists_give_no_results()
    {
        Assert.Empty(RankFusion.Fuse([], []));
    }

    [Fact]
    public void A_topK_below_one_or_a_negative_k_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RankFusion.Fuse([], [], topK: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RankFusion.Fuse([], [], k: -1));
    }

    // ---- HybridSearcher ----

    private static Chunk MakeChunk(int index, string heading, string text) =>
        new("doc.md", "Doc", ["Doc", heading], index, text);

    private static readonly Chunk[] Chunks =
    [
        MakeChunk(0, "Hotels", "The hotel limit is 150 euros per night at any hotel."),
        MakeChunk(1, "Flights", "Book economy flights. A flight under six hours is economy."),
        MakeChunk(2, "Passwords", "Reset your password with the password link."),
    ];

    private static async Task<HybridSearcher> MakeSearcherAsync() =>
        new(await VectorIndex.BuildAsync(Chunks, new KeywordEmbeddingModel("hotel", "flight")), new Bm25Index(Chunks));

    [Fact]
    public async Task A_chunk_found_by_both_methods_comes_first_with_both_ranks()
    {
        var searcher = await MakeSearcherAsync();

        var hits = await searcher.SearchAsync("What is the hotel limit?");

        Assert.Equal("Hotels", hits[0].Chunk.Headings[1]);
        Assert.Equal(1, hits[0].VectorRank);
        Assert.Equal(1, hits[0].KeywordRank);
        Assert.Equal(2.0 / 61, hits[0].Score, 10);
    }

    [Fact]
    public async Task A_chunk_only_vector_search_returns_has_no_keyword_rank()
    {
        var searcher = await MakeSearcherAsync();

        var hits = await searcher.SearchAsync("What is the hotel limit?");

        var vectorOnly = hits.Where(h => h.Chunk.Headings[1] != "Hotels").ToList();
        Assert.NotEmpty(vectorOnly);
        Assert.All(vectorOnly, h => Assert.Null(h.KeywordRank));
        Assert.All(vectorOnly, h => Assert.NotNull(h.VectorRank));
    }

    [Fact]
    public async Task A_question_no_keyword_matches_still_returns_the_vector_results()
    {
        var searcher = await MakeSearcherAsync();

        var hits = await searcher.SearchAsync("pizza recipe");

        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.Null(h.KeywordRank));
    }

    [Fact]
    public async Task CandidatesPerMethod_limits_each_list_before_merging()
    {
        var searcher = await MakeSearcherAsync();

        var hits = await searcher.SearchAsync("What is the hotel limit?", candidatesPerMethod: 1);

        Assert.Single(hits); // vector top 1 and keyword top 1 are the same chunk
    }

    [Fact]
    public async Task Bad_arguments_are_rejected()
    {
        var searcher = await MakeSearcherAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => searcher.SearchAsync("hotel", topK: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => searcher.SearchAsync("hotel", candidatesPerMethod: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => searcher.SearchAsync("hotel", k: -1));
    }
}
