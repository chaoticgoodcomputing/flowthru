namespace Flowthru.Data.Storage;

/// <summary>
/// What every store that holds Flowthru's recorded metadata must offer: a
/// small lock record kept beside the document, read with a version and
/// written only when that version is still current. Core builds the state
/// lock on it (who holds the document, shared or exclusive, until when), so
/// a run and <c>flowthru check</c> never write a document's state at once.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Required of a state store.</strong> A run, <c>flowthru check</c>,
/// <c>migrate --apply</c> or <c>clean --apply</c> over a recorded-metadata
/// document whose store doesn't implement it is refused (FT3031).
/// </para>
/// <para>
/// <strong>The store keeps bytes, Core keeps meaning.</strong> The content is
/// Core's; the store stores it whole and never interprets it. The version is
/// the store's: any token that changes on every write (an S3 ETag, a hash of
/// the content).
/// </para>
/// <para>
/// <strong>Never deleted.</strong> Core releases a lock by writing the record
/// again without its holder, so a record, once written, stays.
/// </para>
/// </remarks>
public interface ISupportsStateLock
{
  /// <summary>
  /// Where the lock record lives (a path, a URI), for messages. Equal for
  /// every instance over the same record and different for different
  /// records, so Core can tell when two documents share one lock. Decided
  /// with no I/O.
  /// </summary>
  string LockLocation { get; }

  /// <summary>
  /// The lock record and its current version; <c>null</c> when none was ever
  /// written.
  /// </summary>
  FlowIO<StateLockRecord?> ReadLock();

  /// <summary>
  /// Write <paramref name="content"/> as the lock record, only when its
  /// current version is <paramref name="expectedVersion"/>; with
  /// <c>null</c>, only when there is no record. Atomic against every other
  /// writer of the same record, in this process or another: of several
  /// writers expecting the same version, exactly one succeeds.
  /// </summary>
  /// <returns>
  /// <c>true</c> when written; <c>false</c>, with nothing changed, when the
  /// record's version isn't <paramref name="expectedVersion"/>.
  /// </returns>
  FlowIO<bool> WriteLock(string content, string? expectedVersion);
}

/// <summary>A lock record as <see cref="ISupportsStateLock.ReadLock"/> found it.</summary>
/// <param name="Content">What Core last wrote.</param>
/// <param name="Version">The store's token for this write; pass it to <see cref="ISupportsStateLock.WriteLock"/> to replace it.</param>
public sealed record StateLockRecord(string Content, string Version);
