namespace LocalRag.Core.Storage;

/// <param name="Snapshot">The snapshot that is current after the refresh.</param>
/// <param name="Source">Whether the index was loaded, updated or rebuilt.</param>
/// <param name="Reason">What happened, in plain words.</param>
/// <param name="Replaced">True if a new snapshot was swapped in. False if nothing had changed and the old one stays.</param>
public sealed record RefreshResult(IndexSnapshot Snapshot, IndexSource Source, string Reason, bool Replaced);

/// <summary>
/// Holds the current <see cref="IndexSnapshot"/>. A search reads <see cref="Current"/> once and uses that
/// snapshot until it is done. A refresh builds a new snapshot on the side and swaps it in with one assignment.
/// A search is therefore never blocked by indexing, and never sees a half-updated index.
/// </summary>
public sealed class SnapshotHolder(IndexBuilder builder, string documentsDirectory)
{
    private IndexSnapshot? _current;
    private readonly SemaphoreSlim _oneRefreshAtATime = new(1, 1);

    /// <summary>The snapshot to search, or null until the first refresh has finished. Read it once per search.</summary>
    public IndexSnapshot? Current => Volatile.Read(ref _current);

    /// <summary>
    /// Brings the index up to date with the documents folder and swaps in a new snapshot.
    /// Only one refresh runs at a time: a second call waits. Otherwise an older refresh could finish last
    /// and overwrite a newer one. If a refresh fails, the old snapshot stays current.
    /// If nothing changed, the old snapshot stays too.
    /// </summary>
    public async Task<RefreshResult> RefreshAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        await _oneRefreshAtATime.WaitAsync(cancellationToken);
        try
        {
            var opened = await builder.OpenAsync(documentsDirectory, log, cancellationToken);

            var existing = Current;
            if (existing is not null && opened.Source == IndexSource.Loaded)
            {
                return new RefreshResult(existing, opened.Source, opened.Reason, Replaced: false);
            }

            var snapshot = IndexSnapshot.Create((existing?.Version ?? 0) + 1, opened.Index);
            Volatile.Write(ref _current, snapshot); // the swap: one reference, replaced in one step
            return new RefreshResult(snapshot, opened.Source, opened.Reason, Replaced: true);
        }
        finally
        {
            _oneRefreshAtATime.Release();
        }
    }
}
