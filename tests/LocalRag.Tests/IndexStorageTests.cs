using LocalRag.Core.Chunking;
using LocalRag.Core.Search;
using LocalRag.Core.Storage;

namespace LocalRag.Tests;

/// <summary>A temporary folder that is deleted when the test ends.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "localrag-tests-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Write(string name, string text)
    {
        var full = File(name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, text);
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

public class IndexStorageTests
{
    private static readonly IndexSettings Settings = new("model-a", "doc: ", "query: ", 1200, 150);

    private static StoredIndex Sample() => new(
        StoredIndex.CurrentFormatVersion,
        Settings,
        [new StoredDocument("a.md", "abc123")],
        [new StoredChunk("a.md", "Doc A", ["Doc A", "Hotels"], 0, "Hotel text.", [0.1f, -0.25f, 0.333333343f])]);

    // ---- IndexStore ----

    [Fact]
    public void A_saved_index_is_read_back_exactly()
    {
        using var folder = new TempFolder();
        var store = new IndexStore(folder.File("data/index.json"));
        var original = Sample();

        store.Save(original);
        var loaded = store.TryLoad(out var problem);

        Assert.Null(problem);
        Assert.NotNull(loaded);
        Assert.Equal(original.Settings, loaded.Settings);
        Assert.Equal(original.Documents, loaded.Documents);
        var chunk = Assert.Single(loaded.Chunks);
        Assert.Equal(["Doc A", "Hotels"], chunk.Headings);
        Assert.Equal("Hotel text.", chunk.Text);
        Assert.Equal(original.Chunks[0].Vector, chunk.Vector); // the exact same floats, not "close"
    }

    [Fact]
    public void Save_creates_the_folder_and_leaves_no_temporary_file()
    {
        using var folder = new TempFolder();
        var path = folder.File("data/deeper/index.json");

        new IndexStore(path).Save(Sample());

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_missing_file_gives_no_index_and_no_problem()
    {
        using var folder = new TempFolder();

        var loaded = new IndexStore(folder.File("index.json")).TryLoad(out var problem);

        Assert.Null(loaded);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("{\"FormatVersion\":1")] // cut off in the middle, like a crash while writing
    [InlineData("null")]
    [InlineData("{}")]
    public void A_damaged_file_gives_no_index_and_a_problem(string content)
    {
        using var folder = new TempFolder();
        folder.Write("index.json", content);

        var loaded = new IndexStore(folder.File("index.json")).TryLoad(out var problem);

        Assert.Null(loaded);
        Assert.Contains("damaged", problem);
    }

    [Fact]
    public void A_file_with_another_format_version_is_not_used()
    {
        using var folder = new TempFolder();
        var store = new IndexStore(folder.File("index.json"));
        store.Save(Sample() with { FormatVersion = 99 });

        var loaded = store.TryLoad(out var problem);

        Assert.Null(loaded);
        Assert.Contains("format version 99", problem);
    }

    [Fact]
    public void Vectors_of_different_lengths_in_the_file_are_rejected()
    {
        using var folder = new TempFolder();
        var store = new IndexStore(folder.File("index.json"));
        var chunk = Sample().Chunks[0];
        store.Save(Sample() with { Chunks = [chunk, chunk with { Index = 1, Vector = [1f, 2f] }] });

        var loaded = store.TryLoad(out var problem);

        Assert.Null(loaded);
        Assert.Contains("different lengths", problem);
    }

    [Fact]
    public void Saving_again_replaces_the_old_index()
    {
        using var folder = new TempFolder();
        var store = new IndexStore(folder.File("index.json"));
        store.Save(Sample());

        store.Save(Sample() with { Documents = [new StoredDocument("b.md", "new")] });

        Assert.Equal("b.md", store.TryLoad(out _)!.Documents[0].Path);
    }

    [Fact]
    public void A_half_written_temporary_file_from_a_crash_does_not_harm_the_good_index()
    {
        using var folder = new TempFolder();
        var store = new IndexStore(folder.File("index.json"));
        store.Save(Sample());
        File.WriteAllText(folder.File("index.json.tmp"), "{\"FormatVersion\":1,\"Chunks\":[{\"Doc"); // a crash while writing

        var loaded = store.TryLoad(out var problem);
        Assert.Null(problem);
        Assert.NotNull(loaded);

        store.Save(Sample()); // the next save simply overwrites the leftover
        Assert.False(File.Exists(folder.File("index.json.tmp")));
        Assert.NotNull(store.TryLoad(out _));
    }

    [Fact]
    public void A_failed_save_leaves_the_old_index_untouched()
    {
        using var folder = new TempFolder();
        var store = new IndexStore(folder.File("index.json"));
        store.Save(Sample());
        var before = File.ReadAllText(folder.File("index.json"));
        Directory.CreateDirectory(folder.File("index.json.tmp")); // a folder where the temporary file should go, so writing it fails

        Assert.ThrowsAny<Exception>(() => store.Save(Sample() with { Documents = [new StoredDocument("other.md", "x")] }));

        Assert.Equal(before, File.ReadAllText(folder.File("index.json")));
    }

    // ---- IndexSettings ----

    [Fact]
    public void Settings_name_what_is_different()
    {
        var other = Settings with { EmbeddingModel = "model-b", MaxChars = 800 };

        Assert.Equal(["embedding model", "chunk size"], Settings.Differences(other));
        Assert.Empty(Settings.Differences(Settings with { }));
        Assert.Equal(["embedding prefix"], Settings.Differences(Settings with { QueryPrefix = "q: " }));
    }

    // ---- VectorIndex.FromVectors ----

    private static Chunk MakeChunk(int index, string heading, string text) =>
        new("doc.md", "Doc", ["Doc", heading], index, text);

    private static readonly Chunk[] Chunks =
    [
        MakeChunk(0, "Hotels", "The hotel limit is 150 euros per night at any hotel."),
        MakeChunk(1, "Flights", "Book economy flights. A flight under six hours is economy."),
    ];

    [Fact]
    public async Task An_index_made_from_saved_vectors_searches_like_the_original()
    {
        var model = new KeywordEmbeddingModel("hotel", "flight");
        var original = await VectorIndex.BuildAsync(Chunks, model);

        var copy = VectorIndex.FromVectors(original.Chunks, original.Vectors, new KeywordEmbeddingModel("hotel", "flight"));
        var a = await original.SearchAsync("hotel limit");
        var b = await copy.SearchAsync("hotel limit");

        Assert.Equal(a.Select(h => h.Chunk.Id), b.Select(h => h.Chunk.Id));
        Assert.Equal(a[0].Score, b[0].Score, 5);
    }

    [Fact]
    public void FromVectors_does_not_use_the_embedding_model()
    {
        var model = new KeywordEmbeddingModel("hotel");

        VectorIndex.FromVectors(Chunks, [[1f], [0f]], model);

        Assert.Empty(model.Requests);
    }

    [Fact]
    public void FromVectors_checks_the_counts_and_lengths()
    {
        var model = new KeywordEmbeddingModel("hotel");

        Assert.Throws<ArgumentException>(() => VectorIndex.FromVectors(Chunks, [[1f]], model));
        Assert.Throws<InvalidOperationException>(() => VectorIndex.FromVectors(Chunks, [[1f], [1f, 2f]], model));
    }

    // ---- IndexBuilder ----

    private static IndexBuilder MakeBuilder(
        KeywordEmbeddingModel model, TempFolder folder, IndexSettings? settings = null, ChunkerOptions? chunker = null) =>
        new(model, settings ?? Settings, new IndexStore(folder.File("data/index.json")), new Chunker(chunker));

    private static TempFolder FolderWithDocuments()
    {
        var folder = new TempFolder();
        folder.Write("documents/hotels.md", "# Expenses\n\n## Hotels\n\nThe hotel limit is 150 euros per night.\n");
        folder.Write("documents/flights.md", "# Travel\n\n## Flights\n\nBook economy flights for any flight.\n");
        return folder;
    }

    [Fact]
    public async Task The_first_open_builds_and_saves_the_index()
    {
        using var folder = FolderWithDocuments();
        var model = new KeywordEmbeddingModel("hotel", "flight");

        var opened = await MakeBuilder(model, folder).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Rebuilt, opened.Source);
        Assert.Equal("no saved index", opened.Reason);
        Assert.NotEmpty(model.Requests);
        Assert.True(File.Exists(folder.File("data/index.json")));
        Assert.Equal(opened.Chunks.Count, opened.Index.Count);
    }

    [Fact]
    public async Task The_second_open_loads_the_saved_index_without_the_embedding_model()
    {
        using var folder = FolderWithDocuments();
        var first = await MakeBuilder(new KeywordEmbeddingModel("hotel", "flight"), folder).OpenAsync(folder.File("documents"));

        var secondModel = new KeywordEmbeddingModel("hotel", "flight");
        var second = await MakeBuilder(secondModel, folder).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Loaded, second.Source);
        Assert.Empty(secondModel.Requests); // nothing was embedded
        Assert.Equal(first.Chunks.Select(c => c.Id), second.Chunks.Select(c => c.Id));
        Assert.Equal(first.Chunks.Select(c => c.SearchText), second.Chunks.Select(c => c.SearchText));
        var answer = await second.Index.SearchAsync("hotel limit");
        Assert.Equal("Hotels", answer[0].Chunk.Headings[^1]);
    }

    [Fact]
    public async Task A_changed_document_updates_the_index()
    {
        using var folder = FolderWithDocuments();
        await MakeBuilder(new KeywordEmbeddingModel("hotel", "flight"), folder).OpenAsync(folder.File("documents"));
        folder.Write("documents/hotels.md", "# Expenses\n\n## Hotels\n\nThe hotel limit is now 200 euros per night.\n");

        var model = new KeywordEmbeddingModel("hotel", "flight");
        var opened = await MakeBuilder(model, folder).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Updated, opened.Source);
        Assert.Equal("1 changed; 1 unchanged and reused", opened.Reason);
        Assert.Contains(opened.Chunks, c => c.Text.Contains("200 euros"));
    }

    [Fact]
    public async Task An_added_or_deleted_document_updates_the_index()
    {
        using var folder = FolderWithDocuments();
        await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder).OpenAsync(folder.File("documents"));

        folder.Write("documents/new.md", "# New\n\nSomething new.\n");
        var added = await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder).OpenAsync(folder.File("documents"));
        File.Delete(folder.File("documents/new.md"));
        File.Delete(folder.File("documents/flights.md"));
        var deleted = await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Updated, added.Source);
        Assert.Equal("1 added; 2 unchanged and reused", added.Reason);
        Assert.Contains(added.Chunks, c => c.DocumentPath == "new.md");
        Assert.Equal(IndexSource.Updated, deleted.Source);
        Assert.Equal("2 removed; 1 unchanged and reused", deleted.Reason);
        Assert.DoesNotContain(deleted.Chunks, c => c.DocumentPath is "new.md" or "flights.md");
    }

    [Fact]
    public async Task Changing_the_embedding_model_rebuilds_the_index()
    {
        using var folder = FolderWithDocuments();
        await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder).OpenAsync(folder.File("documents"));

        var model = new KeywordEmbeddingModel("hotel");
        var opened = await MakeBuilder(model, folder, Settings with { EmbeddingModel = "model-b" }).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Rebuilt, opened.Source);
        Assert.Equal("embedding model changed", opened.Reason);
        Assert.NotEmpty(model.Requests);
    }

    [Fact]
    public async Task Changing_a_prefix_or_the_chunk_size_rebuilds_the_index()
    {
        using var folder = FolderWithDocuments();
        await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder).OpenAsync(folder.File("documents"));

        var prefix = await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder, Settings with { DocumentPrefix = "other: " })
            .OpenAsync(folder.File("documents"));
        // The first call above saved an index with the new prefix, so keep that prefix and change only the size.
        var size = await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder, Settings with { DocumentPrefix = "other: ", MaxChars = 500 },
                new ChunkerOptions { MaxChars = 500, OverlapChars = 50 })
            .OpenAsync(folder.File("documents"));

        Assert.Equal("embedding prefix changed", prefix.Reason);
        Assert.Equal("chunk size changed", size.Reason);
    }

    [Fact]
    public async Task A_damaged_index_file_is_rebuilt_and_replaced()
    {
        using var folder = FolderWithDocuments();
        folder.Write("data/index.json", "{\"FormatVersion\":1,\"Chunks\":[{\"Doc");

        var opened = await MakeBuilder(new KeywordEmbeddingModel("hotel"), folder).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Rebuilt, opened.Source);
        Assert.Contains("damaged", opened.Reason);
        Assert.NotNull(new IndexStore(folder.File("data/index.json")).TryLoad(out _));
    }

    [Fact]
    public async Task A_save_that_fails_does_not_stop_the_index_from_working()
    {
        using var folder = FolderWithDocuments();
        Directory.CreateDirectory(folder.File("data/index.json")); // a folder where the index file should be
        var messages = new List<string>();

        var opened = await MakeBuilder(new KeywordEmbeddingModel("hotel", "flight"), folder)
            .OpenAsync(folder.File("documents"), messages.Add);

        Assert.Equal(IndexSource.Rebuilt, opened.Source);
        Assert.True(opened.Index.Count > 0);
        Assert.Contains(messages, m => m.StartsWith("Could not save the index"));
    }
}
