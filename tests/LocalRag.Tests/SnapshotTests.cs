using LocalRag.Core;
using LocalRag.Core.Chunking;
using LocalRag.Core.Search;
using LocalRag.Core.Storage;

namespace LocalRag.Tests;

/// <summary>
/// An embedding model for tests that can be told to wait or to fail, so a test can freeze a search or a refresh
/// at an exact moment. Questions (they start with the query prefix) and documents have separate gates.
/// </summary>
internal sealed class GatedEmbeddingModel(KeywordEmbeddingModel inner) : IEmbeddingModel
{
    private TaskCompletionSource? _questionGate;
    private TaskCompletionSource? _documentGate;

    public bool FailDocuments { get; set; }

    public void CloseQuestionGate() => _questionGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void OpenQuestionGate() => _questionGate?.TrySetResult();
    public void CloseDocumentGate() => _documentGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void OpenDocumentGate() => _documentGate?.TrySetResult();

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        var isQuestion = texts.Count > 0 && texts[0].StartsWith(EmbeddingPrefixes.Query, StringComparison.Ordinal);
        if (!isQuestion && FailDocuments)
        {
            throw new InvalidOperationException("The embedding model failed.");
        }

        var gate = isQuestion ? _questionGate : _documentGate;
        if (gate is not null)
        {
            await gate.Task;
        }
        return await inner.EmbedAsync(texts, cancellationToken);
    }
}

public class SnapshotTests
{
    private static readonly IndexSettings Settings = new("model-a", "search_document: ", "search_query: ", 1200, 150);

    private static (SnapshotHolder Holder, GatedEmbeddingModel Model) Make(TempFolder folder)
    {
        var model = new GatedEmbeddingModel(new KeywordEmbeddingModel("hotel", "flight"));
        var builder = new IndexBuilder(model, Settings, new IndexStore(folder.File("data/index.json")), new Chunker());
        return (new SnapshotHolder(builder, folder.File("documents")), model);
    }

    private static TempFolder FolderWithDocuments()
    {
        var folder = new TempFolder();
        folder.Write("documents/hotels.md", "# Expenses\n\n## Hotels\n\nThe hotel limit is 150 euros per night.\n");
        folder.Write("documents/flights.md", "# Travel\n\n## Flights\n\nBook economy flights for any flight.\n");
        return folder;
    }

    private static void ChangeHotels(TempFolder folder) =>
        folder.Write("documents/hotels.md", "# Expenses\n\n## Hotels\n\nThe hotel limit is now 200 euros per night.\n");

    [Fact]
    public async Task There_is_no_current_snapshot_before_the_first_refresh()
    {
        using var folder = FolderWithDocuments();
        var (holder, _) = Make(folder);

        Assert.Null(holder.Current);
        await holder.RefreshAsync();
        Assert.NotNull(holder.Current);
    }

    [Fact]
    public async Task A_snapshot_has_a_vector_index_and_a_keyword_index_over_the_same_chunks()
    {
        using var folder = FolderWithDocuments();
        var (holder, _) = Make(folder);

        var result = await holder.RefreshAsync();

        var snapshot = result.Snapshot;
        Assert.True(result.Replaced);
        Assert.Equal(1, snapshot.Version);
        Assert.Same(snapshot, holder.Current);
        Assert.Equal(snapshot.Chunks.Count, snapshot.Vector.Count);
        Assert.Equal(snapshot.Chunks.Count, snapshot.Keyword.Count);
        var hits = await snapshot.SearchAsync("hotel limit");
        Assert.Equal("Hotels", hits[0].Chunk.Headings[^1]);
    }

    [Fact]
    public async Task A_refresh_with_nothing_changed_keeps_the_same_snapshot()
    {
        using var folder = FolderWithDocuments();
        var (holder, _) = Make(folder);
        var first = await holder.RefreshAsync();

        var second = await holder.RefreshAsync();

        Assert.False(second.Replaced);
        Assert.Equal(IndexSource.Loaded, second.Source);
        Assert.Same(first.Snapshot, second.Snapshot);
        Assert.Equal(1, holder.Current!.Version);
    }

    [Fact]
    public async Task A_refresh_after_a_change_swaps_in_a_new_snapshot_and_leaves_the_old_one_unchanged()
    {
        using var folder = FolderWithDocuments();
        var (holder, _) = Make(folder);
        var old = (await holder.RefreshAsync()).Snapshot;
        ChangeHotels(folder);

        var result = await holder.RefreshAsync();

        Assert.True(result.Replaced);
        Assert.Equal(IndexSource.Updated, result.Source);
        Assert.Equal(2, holder.Current!.Version);
        Assert.NotSame(old, holder.Current);
        Assert.Contains(holder.Current.Chunks, c => c.Text.Contains("200 euros"));
        Assert.Contains(old.Chunks, c => c.Text.Contains("150 euros")); // the old snapshot still has the old text
        Assert.DoesNotContain(old.Chunks, c => c.Text.Contains("200 euros"));
    }

    [Fact]
    public async Task A_search_that_started_before_the_swap_finishes_on_the_old_snapshot()
    {
        using var folder = FolderWithDocuments();
        var (holder, model) = Make(folder);
        await holder.RefreshAsync();

        // Freeze a search at the moment it embeds the question.
        model.CloseQuestionGate();
        var snapshotOfTheSearch = holder.Current!;
        var pendingSearch = snapshotOfTheSearch.SearchAsync("hotel limit");
        Assert.False(pendingSearch.IsCompleted);

        // While it is frozen, a document changes and a refresh swaps in a new snapshot.
        ChangeHotels(folder);
        await holder.RefreshAsync();
        Assert.Equal(2, holder.Current!.Version);

        // Let the frozen search continue. It must still answer from the snapshot it started on.
        model.OpenQuestionGate();
        var oldAnswer = await pendingSearch;
        var newAnswer = await holder.Current.SearchAsync("hotel limit");

        Assert.Contains(oldAnswer, h => h.Chunk.Text.Contains("150 euros"));
        Assert.DoesNotContain(oldAnswer, h => h.Chunk.Text.Contains("200 euros"));
        Assert.Contains(newAnswer, h => h.Chunk.Text.Contains("200 euros"));
        Assert.DoesNotContain(newAnswer, h => h.Chunk.Text.Contains("150 euros"));
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_old_snapshot_and_the_next_refresh_works()
    {
        using var folder = FolderWithDocuments();
        var (holder, model) = Make(folder);
        var old = (await holder.RefreshAsync()).Snapshot;
        ChangeHotels(folder);

        model.FailDocuments = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => holder.RefreshAsync());
        Assert.Same(old, holder.Current);

        model.FailDocuments = false;
        var retry = await holder.RefreshAsync();
        Assert.True(retry.Replaced);
        Assert.Equal(2, holder.Current!.Version);
    }

    [Fact]
    public async Task Two_refreshes_at_the_same_time_run_one_after_the_other()
    {
        using var folder = FolderWithDocuments();
        var (holder, model) = Make(folder);

        // The first refresh starts and stops while it embeds the documents. The second one starts meanwhile.
        model.CloseDocumentGate();
        var first = holder.RefreshAsync();
        var second = holder.RefreshAsync();
        model.OpenDocumentGate();
        var firstResult = await first;
        var secondResult = await second;

        // If they had run at the same time, both would have built the index. Because the second waited,
        // it found the index the first one had saved.
        Assert.Equal(IndexSource.Rebuilt, firstResult.Source);
        Assert.Equal(IndexSource.Loaded, secondResult.Source);
        Assert.False(secondResult.Replaced);
        Assert.Equal(1, holder.Current!.Version);
    }

    [Fact]
    public async Task A_refresh_that_is_cancelled_while_waiting_does_not_block_the_others()
    {
        using var folder = FolderWithDocuments();
        var (holder, model) = Make(folder);
        model.CloseDocumentGate();
        var first = holder.RefreshAsync();

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holder.RefreshAsync(cancellationToken: cancelled.Token));

        model.OpenDocumentGate();
        await first;
        var third = await holder.RefreshAsync();
        Assert.Equal(1, third.Snapshot.Version);
    }
}
