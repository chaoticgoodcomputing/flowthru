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
  /// <returns>
  /// <c>false</c> when the changes weren't saved: the document can't be used,
  /// or writing it failed. The caller reports it, since a lost invalid mark
  /// would let a later run read data a check failed.
  /// </returns>
  public static async Task<bool> SaveAsync(
    IItem<RecordedMetadata> item,
    IReadOnlyDictionary<string, InvalidityChange> changes,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(item);
    ArgumentNullException.ThrowIfNull(changes);
    if (changes.Count == 0)
      return true;
    var load = await LoadAsync(item, cancellationToken).ConfigureAwait(false);
    if (!load.TryGetMetadata(out var stored))
      return false;
    var marks = new Dictionary<string, InvalidItemMark>(
      stored.InvalidItems,
      StringComparer.Ordinal
    );
    foreach (var (label, change) in changes)
    {
      if (marks.TryGetValue(label, out var prior) && prior.RecordedAt > change.At)
        continue;
      if (change.Mark is null)
        marks.Remove(label);
      else
        marks[label] = change.Mark;
    }
    var updated = stored with
    {
      SchemaVersion = RecordedMetadataSchema.CurrentVersion,
      InvalidItems = marks,
    };
    var written = await StoredDocuments
      .WriteAsync(item, updated, cancellationToken)
      .ConfigureAwait(false);
    return written is EffResult<FlowUnit>.Success;
  }
}
