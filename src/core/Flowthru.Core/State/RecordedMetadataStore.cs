using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Validation.PreFlight;

namespace Flowthru.State;

/// <summary>
/// A change a run made to an item's invalid mark: <see cref="Mark"/> set, or
/// cleared when <c>null</c>, at <see cref="At"/>. Saves merge changes
/// last-write-wins by <see cref="At"/>, so concurrent runs keep each other's
/// disjoint marks.
/// </summary>
/// <param name="Mark">The new mark; <c>null</c> when the mark was cleared.</param>
/// <param name="At">When the change was made.</param>
public sealed record InvalidityChange(InvalidItemMark? Mark, DateTimeOffset At);

/// <summary>
/// A change to a namespace's ownership record: <see cref="Record"/> made, or
/// removed when <c>null</c> (the namespace was dropped), at <see cref="At"/>.
/// Saves merge changes last-write-wins by <see cref="At"/>.
/// </summary>
/// <param name="Record">The new record; <c>null</c> when the record is removed.</param>
/// <param name="At">When the change was made.</param>
public sealed record OwnershipChange(OwnershipRecord? Record, DateTimeOffset At);

/// <summary>
/// A change to a table's ownership record: <see cref="Record"/> made, or
/// removed when <c>null</c> (the table was dropped), at <see cref="At"/>.
/// Saves merge changes last-write-wins by <see cref="At"/>.
/// </summary>
/// <param name="Record">The new record; <c>null</c> when the record is removed.</param>
/// <param name="At">When the change was made.</param>
public sealed record TableOwnershipChange(TableOwnershipRecord? Record, DateTimeOffset At);

/// <summary>
/// Load and save helpers for the <see cref="IItem{T}"/> over a catalog's
/// <see cref="RecordedMetadata"/>.
/// </summary>
/// <remarks>
/// A document a run can't use (older, newer, unreadable;
/// <see cref="RecordedMetadataLoad"/>) is never written over: it holds state
/// no run can regenerate.
/// </remarks>
public static class RecordedMetadataStore
{
  /// <summary>
  /// Load the document and say what was found. Never throws on a storage or
  /// parse failure; that's <see cref="RecordedMetadataLoad.Unreadable"/>.
  /// </summary>
  public static async Task<RecordedMetadataLoad> LoadAsync(
    IItem<RecordedMetadata> item,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(item);
    var exists = await item.Exists().Run(cancellationToken).ConfigureAwait(false);
    switch (exists)
    {
      case EffResult<bool>.Success { Value: false }:
        return new RecordedMetadataLoad.Missing();
      case EffResult<bool>.Failure existsFailed:
        return new RecordedMetadataLoad.Unreadable(
          $"its storage couldn't be reached: {existsFailed.Error.Message}",
          await StoredDocuments.LocationOfAsync(item, cancellationToken).ConfigureAwait(false)
        );
    }

    var loaded = await item.Load().Run(cancellationToken).ConfigureAwait(false);
    var location = await StoredDocuments
      .LocationOfAsync(item, cancellationToken)
      .ConfigureAwait(false);
    if (loaded is EffResult<RecordedMetadata>.Failure loadFailed)
      return new RecordedMetadataLoad.Unreadable(loadFailed.Error.Message, location);
    var metadata = ((EffResult<RecordedMetadata>.Success)loaded).Value;
    return RecordedMetadataLoad.Classify(
      metadata?.SchemaVersion ?? 0,
      RecordedMetadataSchema.CurrentVersion,
      location,
      metadata ?? RecordedMetadata.Empty
    );
  }

  /// <summary>
  /// The pre-flight error a document a run can't use fails it with;
  /// <c>null</c> when the run can use <paramref name="load"/>.
  /// </summary>
  public static PreFlightError? RefusalOf(RecordedMetadataLoad load) =>
    load switch
    {
      RecordedMetadataLoad.Missing or RecordedMetadataLoad.Current => null,
      RecordedMetadataLoad.Older older => new PreFlightError.StateNeedsMigration(
        "recorded metadata",
        older.Location,
        older.FoundVersion,
        RecordedMetadataSchema.CurrentVersion
      ),
      RecordedMetadataLoad.Newer newer => new PreFlightError.RecordedMetadataRefused(
        newer.Location,
        newer.FoundVersion,
        "It was written by a newer Flowthru: run that version, or upgrade this one."
      ),
      RecordedMetadataLoad.Unreadable unreadable => new PreFlightError.RecordedMetadataRefused(
        unreadable.Location,
        null,
        $"Reading it failed: {unreadable.Detail.TrimEnd('.')}. Restore it from a backup or "
          + "version control."
      ),
      _ => throw new InvalidOperationException("Unreachable: RecordedMetadataLoad is a closed sum"),
    };

  /// <summary>
  /// Merge <paramref name="changes"/> into the stored document (re-loaded just
  /// before saving) and write it, through the binding's staged write when it
  /// has one. Each change replaces the stored mark when it is at least as
  /// recent. Writes nothing when there are no changes or the stored document
  /// can't be used.
  /// </summary>
  /// <param name="writeLock">
  /// The state lock the save goes under: an operation holding the document's
  /// lock shared takes its writer slot for the re-load, merge and write.
  /// <see cref="StateWriteLock.Unlocked"/> writes without one, so an
  /// overlapping operation may lose this save or have it lost.
  /// </param>
  /// <returns>
  /// <c>false</c> when the changes weren't saved: the document can't be used,
  /// or writing it failed. The caller reports it, since a lost invalid mark
  /// would let a later run read data a check failed.
  /// </returns>
  public static Task<bool> SaveAsync(
    IItem<RecordedMetadata> item,
    IReadOnlyDictionary<string, InvalidityChange> changes,
    StateWriteLock writeLock,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(item);
    ArgumentNullException.ThrowIfNull(changes);
    ArgumentNullException.ThrowIfNull(writeLock);
    return changes.Count == 0
      ? Task.FromResult(true)
      : UpdateAsync(
        item,
        writeLock,
        stored =>
          stored with
          {
            InvalidItems = Merge(
              stored.InvalidItems,
              changes,
              m => m.RecordedAt,
              c => c.Mark,
              c => c.At
            ),
          },
        cancellationToken
      );
  }

  /// <summary>
  /// Merge ownership <paramref name="changes"/>, keyed by namespace key, into
  /// the stored document (re-loaded just before saving) and write it, as
  /// <see cref="SaveAsync"/> does for invalid marks. Each change replaces the
  /// stored record when it is at least as recent.
  /// </summary>
  /// <param name="writeLock">
  /// The state lock the save goes under: an operation holding the document's
  /// lock shared takes its writer slot for the re-load, merge and write.
  /// <see cref="StateWriteLock.Unlocked"/> writes without one, so an
  /// overlapping operation may lose this save or have it lost.
  /// </param>
  /// <returns>
  /// <c>false</c> when the changes weren't saved: the document can't be used,
  /// or writing it failed.
  /// </returns>
  public static Task<bool> SaveOwnershipAsync(
    IItem<RecordedMetadata> item,
    IReadOnlyDictionary<string, OwnershipChange> changes,
    StateWriteLock writeLock,
    CancellationToken cancellationToken = default
  ) =>
    SaveOwnershipAsync(
      item,
      changes,
      new Dictionary<string, TableOwnershipChange>(StringComparer.Ordinal),
      writeLock,
      cancellationToken
    );

  /// <summary>
  /// Merge namespace ownership <paramref name="namespaces"/>, keyed by
  /// namespace key, and table ownership <paramref name="tables"/>, keyed by
  /// table key, into the stored document (re-loaded just before saving) and
  /// write it in one save, as <see cref="SaveAsync"/> does for invalid marks.
  /// Each change replaces the stored record when it is at least as recent.
  /// </summary>
  /// <param name="writeLock">
  /// The state lock the save goes under, as for the namespace-only overload.
  /// </param>
  /// <returns>
  /// <c>false</c> when the changes weren't saved: the document can't be used,
  /// or writing it failed.
  /// </returns>
  public static Task<bool> SaveOwnershipAsync(
    IItem<RecordedMetadata> item,
    IReadOnlyDictionary<string, OwnershipChange> namespaces,
    IReadOnlyDictionary<string, TableOwnershipChange> tables,
    StateWriteLock writeLock,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(item);
    ArgumentNullException.ThrowIfNull(namespaces);
    ArgumentNullException.ThrowIfNull(tables);
    ArgumentNullException.ThrowIfNull(writeLock);
    return namespaces.Count == 0 && tables.Count == 0
      ? Task.FromResult(true)
      : UpdateAsync(
        item,
        writeLock,
        stored =>
          stored with
          {
            OwnedNamespaces = Merge(
              stored.OwnedNamespaces,
              namespaces,
              r => r.RecordedAt,
              c => c.Record,
              c => c.At
            ),
            OwnedTables = Merge(
              stored.OwnedTables,
              tables,
              r => r.RecordedAt,
              c => c.Record,
              c => c.At
            ),
          },
        cancellationToken
      );
  }

  private static Task<bool> UpdateAsync(
    IItem<RecordedMetadata> item,
    StateWriteLock writeLock,
    Func<RecordedMetadata, RecordedMetadata> update,
    CancellationToken cancellationToken
  ) =>
    // Under a run's shared state lock, the re-load, merge and write take the
    // document's writer slot, so concurrent runs never lose each other's saves.
    writeLock.WritingAsync(
      item,
      () => LoadMergeAndWriteAsync(item, update, cancellationToken),
      cancellationToken
    );

  private static async Task<bool> LoadMergeAndWriteAsync(
    IItem<RecordedMetadata> item,
    Func<RecordedMetadata, RecordedMetadata> update,
    CancellationToken cancellationToken
  )
  {
    var load = await LoadAsync(item, cancellationToken).ConfigureAwait(false);
    if (!load.TryGetMetadata(out var stored))
      return false;
    var updated = update(stored) with { SchemaVersion = RecordedMetadataSchema.CurrentVersion };
    var written = await StoredDocuments
      .WriteAsync(item, updated, cancellationToken)
      .ConfigureAwait(false);
    return written is EffResult<FlowUnit>.Success;
  }

  /// <summary>
  /// <paramref name="stored"/> with each change applied that is at least as
  /// recent as the entry it replaces; a change to <c>null</c> removes it.
  /// </summary>
  private static Dictionary<string, TEntry> Merge<TEntry, TChange>(
    IReadOnlyDictionary<string, TEntry> stored,
    IReadOnlyDictionary<string, TChange> changes,
    Func<TEntry, DateTimeOffset> recordedAt,
    Func<TChange, TEntry?> entryOf,
    Func<TChange, DateTimeOffset> changedAt
  )
    where TEntry : class
  {
    var merged = new Dictionary<string, TEntry>(stored, StringComparer.Ordinal);
    foreach (var (key, change) in changes)
    {
      if (merged.TryGetValue(key, out var prior) && recordedAt(prior) > changedAt(change))
        continue;
      if (entryOf(change) is { } entry)
        merged[key] = entry;
      else
        merged.Remove(key);
    }
    return merged;
  }
}
