using LocalRag.Core.Chunking;
using LocalRag.Core.Storage;

namespace LocalRag.Tests;

public class IndexUpdateTests
{
    private static readonly IndexSettings Settings = new("model-a", "search_document: ", "search_query: ", 1200, 150);

    private static IndexBuilder MakeBuilder(KeywordEmbeddingModel model, TempFolder folder) =>
        new(model, Settings, new IndexStore(folder.File("data/index.json")), new Chunker());

    private static KeywordEmbeddingModel Model() => new("hotel", "flight", "passport");

    private static TempFolder FolderWithThreeDocuments()
    {
        var folder = new TempFolder();
        folder.Write("documents/a.md", "# Hotels\n\nThe hotel limit is 150 euros per night.\n");
        folder.Write("documents/b.md", "# Flights\n\nBook economy flights for any flight.\n");
        folder.Write("documents/c.md", "# Passports\n\nRenew your passport before it expires.\n");
        return folder;
    }

    private static async Task<OpenedIndex> OpenAsync(TempFolder folder, KeywordEmbeddingModel model) =>
        await MakeBuilder(model, folder).OpenAsync(folder.File("documents"));

    private static List<string> EmbeddedTexts(KeywordEmbeddingModel model) => model.Requests.SelectMany(r => r).ToList();

    [Fact]
    public async Task Only_the_changed_document_is_sent_to_the_embedding_model()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        folder.Write("documents/a.md", "# Hotels\n\nThe hotel limit is now 200 euros per night.\n");

        var model = Model();
        var opened = await OpenAsync(folder, model);

        Assert.Equal(IndexSource.Updated, opened.Source);
        Assert.Equal("1 changed; 2 unchanged and reused", opened.Reason);
        var texts = EmbeddedTexts(model);
        var only = Assert.Single(texts);
        Assert.Contains("200 euros", only);
    }

    [Fact]
    public async Task A_new_document_is_embedded_and_the_others_are_reused()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        folder.Write("documents/d.md", "# Visas\n\nA visa is needed for some countries.\n");

        var model = Model();
        var opened = await OpenAsync(folder, model);

        Assert.Equal("1 added; 3 unchanged and reused", opened.Reason);
        Assert.Contains("visa", Assert.Single(EmbeddedTexts(model)));
        Assert.Contains(opened.Chunks, c => c.DocumentPath == "d.md");
    }

    [Fact]
    public async Task A_deleted_document_is_dropped_without_using_the_embedding_model()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        File.Delete(folder.File("documents/b.md"));

        var model = Model();
        var opened = await OpenAsync(folder, model);

        Assert.Equal(IndexSource.Updated, opened.Source);
        Assert.Equal("1 removed; 2 unchanged and reused", opened.Reason);
        Assert.Empty(model.Requests);
        Assert.DoesNotContain(opened.Chunks, c => c.DocumentPath == "b.md");
        Assert.Equal(2, opened.Chunks.Select(c => c.DocumentPath).Distinct().Count());
    }

    [Fact]
    public async Task Changed_added_and_removed_documents_are_counted_together()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        folder.Write("documents/a.md", "# Hotels\n\nA different hotel text.\n"); // changed
        File.Delete(folder.File("documents/b.md"));                              // removed
        folder.Write("documents/d.md", "# Visas\n\nA visa text.\n");             // added

        var opened = await OpenAsync(folder, Model());

        Assert.Equal("1 changed, 1 added, 1 removed; 1 unchanged and reused", opened.Reason);
        Assert.Equal(["a.md", "c.md", "d.md"], opened.Chunks.Select(c => c.DocumentPath).Distinct());
    }

    [Fact]
    public async Task Vectors_of_unchanged_documents_are_exactly_the_saved_ones()
    {
        using var folder = FolderWithThreeDocuments();
        var first = await OpenAsync(folder, Model());
        // The new text also mentions a flight, so its vector points in a different direction than before.
        folder.Write("documents/a.md", "# Hotels\n\nThe hotel limit is now 200 euros per night. Flight costs are separate.\n");

        var second = await OpenAsync(folder, Model());

        foreach (var path in new[] { "b.md", "c.md" })
        {
            var before = Vectors(first, path);
            var after = Vectors(second, path);
            Assert.NotEmpty(before);
            Assert.Equal(before, after);
        }
        Assert.NotEqual(Vectors(first, "a.md"), Vectors(second, "a.md")); // the changed one has new vectors
    }

    private static List<float[]> Vectors(OpenedIndex opened, string path) =>
        opened.Chunks.Select((c, i) => (c, i)).Where(x => x.c.DocumentPath == path).Select(x => opened.Index.Vectors[x.i]).ToList();

    [Fact]
    public async Task Chunks_stay_in_document_order_whatever_was_reused()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        folder.Write("documents/b.md", "# Flights\n\nChanged flights text.\n");
        folder.Write("documents/a2.md", "# Between\n\nA document that sorts between a and b.\n");

        var opened = await OpenAsync(folder, Model());

        var order = opened.Chunks.Select(c => c.DocumentPath).Distinct().ToList();
        Assert.Equal(order.OrderBy(p => p, StringComparer.Ordinal), order);
        Assert.Equal(["a.md", "a2.md", "b.md", "c.md"], order);
    }

    [Fact]
    public async Task An_updated_index_is_saved_so_the_next_start_just_loads_it()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        folder.Write("documents/a.md", "# Hotels\n\nThe hotel limit is now 200 euros per night.\n");
        await OpenAsync(folder, Model());

        var model = Model();
        var third = await OpenAsync(folder, model);

        Assert.Equal(IndexSource.Loaded, third.Source);
        Assert.Empty(model.Requests);
        Assert.Contains(third.Chunks, c => c.Text.Contains("200 euros"));
    }

    [Fact]
    public async Task A_document_that_goes_back_to_its_old_text_is_updated_again()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());
        var original = File.ReadAllText(folder.File("documents/a.md"));
        folder.Write("documents/a.md", original + "\nExtra line.\n");
        await OpenAsync(folder, Model());
        folder.Write("documents/a.md", original);

        var opened = await OpenAsync(folder, Model());

        Assert.Equal(IndexSource.Updated, opened.Source);
        Assert.DoesNotContain(opened.Chunks, c => c.Text.Contains("Extra line"));
    }

    [Fact]
    public async Task Other_settings_still_rebuild_everything_even_if_no_document_changed()
    {
        using var folder = FolderWithThreeDocuments();
        await OpenAsync(folder, Model());

        var model = Model();
        var opened = await new IndexBuilder(model, Settings with { EmbeddingModel = "model-b" },
            new IndexStore(folder.File("data/index.json")), new Chunker()).OpenAsync(folder.File("documents"));

        Assert.Equal(IndexSource.Rebuilt, opened.Source);
        Assert.Equal("embedding model changed", opened.Reason);
        Assert.Equal(opened.Chunks.Count, EmbeddedTexts(model).Count); // every chunk was embedded again
    }
}
