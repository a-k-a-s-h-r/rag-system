using LocalRag.Core.Chunking;
using LocalRag.Core.Search;

namespace LocalRag.Tests;

public class VectorSearchTests
{
    private static Chunk MakeChunk(int index, string heading, string text) =>
        new("doc.md", "Doc", ["Doc", heading], index, text);

    private static readonly Chunk[] Chunks =
    [
        MakeChunk(0, "Hotels", "The hotel limit is 150 euros per night at any hotel."),
        MakeChunk(1, "Flights", "Book economy flights. A flight under six hours is economy."),
        MakeChunk(2, "Passwords", "Reset your password with the password link."),
    ];

    private static KeywordEmbeddingModel Model() => new("hotel", "flight", "password");

    // ---- VectorMath ----

    [Fact]
    public void Normalize_gives_a_vector_of_length_one()
    {
        var normalized = VectorMath.Normalize([3f, 4f]);

        Assert.Equal(0.6f, normalized[0], 5);
        Assert.Equal(0.8f, normalized[1], 5);
        Assert.Equal(1f, VectorMath.Dot(normalized, normalized), 5);
    }

    [Fact]
    public void Normalize_does_not_change_the_original_vector()
    {
        var original = new[] { 3f, 4f };

        VectorMath.Normalize(original);

        Assert.Equal([3f, 4f], original);
    }

    [Fact]
    public void Normalize_of_a_zero_vector_gives_zeros_and_no_NaN()
    {
        var normalized = VectorMath.Normalize([0f, 0f, 0f]);

        Assert.Equal([0f, 0f, 0f], normalized);
    }

    [Fact]
    public void Dot_of_normalized_vectors_is_cosine_similarity()
    {
        var same = VectorMath.Dot(VectorMath.Normalize([1f, 1f]), VectorMath.Normalize([5f, 5f]));
        var unrelated = VectorMath.Dot(VectorMath.Normalize([1f, 0f]), VectorMath.Normalize([0f, 1f]));
        var opposite = VectorMath.Dot(VectorMath.Normalize([1f, 0f]), VectorMath.Normalize([-2f, 0f]));

        Assert.Equal(1f, same, 5);
        Assert.Equal(0f, unrelated, 5);
        Assert.Equal(-1f, opposite, 5);
    }

    [Fact]
    public void Dot_of_different_lengths_throws()
    {
        Assert.Throws<ArgumentException>(() => VectorMath.Dot([1f, 2f], [1f]));
    }

    // ---- VectorIndex ----

    [Fact]
    public async Task Search_returns_the_chunk_about_the_same_words_first()
    {
        var index = await VectorIndex.BuildAsync(Chunks, Model());

        var hits = await index.SearchAsync("What is the hotel limit?");

        Assert.Equal("Hotels", hits[0].Chunk.Headings[1]);
        Assert.Equal(1, hits[0].Rank);
        Assert.Equal(1f, hits[0].Score, 3);
    }

    [Fact]
    public async Task Results_are_sorted_best_first_and_ranks_start_at_one()
    {
        var index = await VectorIndex.BuildAsync(Chunks, Model());

        var hits = await index.SearchAsync("flight");

        Assert.Equal([1, 2, 3], hits.Select(h => h.Rank));
        Assert.Equal("Flights", hits[0].Chunk.Headings[1]);
        Assert.True(hits[0].Score >= hits[1].Score && hits[1].Score >= hits[2].Score);
    }

    [Fact]
    public async Task TopK_limits_the_number_of_results()
    {
        var index = await VectorIndex.BuildAsync(Chunks, Model());

        var hits = await index.SearchAsync("hotel", topK: 2);

        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public async Task Equal_scores_keep_document_order()
    {
        var index = await VectorIndex.BuildAsync(Chunks, Model());

        var hits = await index.SearchAsync("nothing in the vocabulary");

        Assert.All(hits, h => Assert.Equal(0f, h.Score));
        Assert.Equal([0, 1, 2], hits.Select(h => h.Chunk.Index));
    }

    [Fact]
    public async Task Document_prefix_is_added_to_chunks_and_query_prefix_to_the_question()
    {
        var model = Model();
        var index = await VectorIndex.BuildAsync(Chunks, model);

        await index.SearchAsync("hotel?");

        Assert.All(model.Requests[0], text => Assert.StartsWith("search_document: ", text));
        Assert.Contains("Doc > Hotels", model.Requests[0][0]); // the SearchText label is embedded too
        Assert.Equal(["search_query: hotel?"], model.Requests[^1]);
    }

    [Fact]
    public async Task Chunks_are_embedded_in_batches()
    {
        var model = Model();
        var chunks = Enumerable.Range(0, 5).Select(i => MakeChunk(i, "H", $"text {i}")).ToList();

        await VectorIndex.BuildAsync(chunks, model, batchSize: 2);

        Assert.Equal([2, 2, 1], model.Requests.Select(r => r.Count));
    }

    [Fact]
    public async Task An_empty_index_returns_no_hits_and_asks_for_nothing()
    {
        var model = Model();

        var index = await VectorIndex.BuildAsync([], model);

        Assert.Equal(0, index.Count);
        Assert.Empty(model.Requests);
        Assert.Empty(index.Search([1f, 0f, 0f]));
    }

    [Fact]
    public async Task TopK_below_one_is_rejected()
    {
        var index = await VectorIndex.BuildAsync(Chunks, Model());

        Assert.Throws<ArgumentOutOfRangeException>(() => index.Search([1f, 0f, 0f], topK: 0));
    }

    [Fact]
    public async Task Search_with_a_vector_of_the_wrong_length_throws()
    {
        var index = await VectorIndex.BuildAsync(Chunks, Model());

        Assert.Throws<ArgumentException>(() => index.Search([1f, 0f]));
    }
}
