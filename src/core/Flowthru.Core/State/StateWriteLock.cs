namespace Flowthru.State;

/// <summary>
/// How a save of a re-loaded, merged and rewritten state document (recorded
/// metadata, the cache manifest) keeps out other operations: under the state
/// lock the operation holds, or <see cref="Unlocked"/>, written without one.
/// </summary>
/// <remarks>
/// <para>
/// Every save names one, so writing without the lock is something a caller
/// asks for rather than what happens when nobody opened a lock. Flowthru's
/// own operations save under the lock they hold. They pass
/// <see cref="Unlocked"/> only where an operation runs without it on purpose:
/// a run with validation off whose lock was refused, which warns and goes
/// ahead as runs did before there was a lock.
/// </para>
/// <para>
/// Under a lock held shared (a run), each save takes the document's writer
/// slot, so the re-load, merge and write is atomic between overlapping runs.
/// Under a lock held exclusively nothing else writes the document, and a save
/// takes no slot.
/// </para>
/// </remarks>
public sealed class StateWriteLock
{
  private StateWriteLock(StateLockSession? session)
  {
    Session = session;
  }

  /// <summary>
  /// Write without the state lock: nothing keeps an overlapping operation
  /// from losing this save or having it lost. For tools and tests that know
  /// nothing else writes the document, and for a run with validation off
  /// whose lock was refused.
  /// </summary>
  public static StateWriteLock Unlocked { get; } = new(null);

  /// <summary>The lock the save goes under; <c>null</c> when <see cref="Unlocked"/>.</summary>
  internal StateLockSession? Session { get; }

  /// <summary><c>true</c> when saves go under no lock.</summary>
  public bool IsUnlocked => Session is null;

  /// <summary>Saves under the locks <paramref name="session"/> holds.</summary>
  internal static StateWriteLock Holding(StateLockSession session)
  {
    ArgumentNullException.ThrowIfNull(session);
    return new StateWriteLock(session);
  }

  /// <summary>
  /// Run <paramref name="save"/>, the re-load, merge and write of
  /// <paramref name="document"/>, under this lock.
  /// </summary>
  internal Task<T> WritingAsync<TDocument, T>(
    Data.Catalog.IItem<TDocument> document,
    Func<Task<T>> save,
    CancellationToken cancellationToken
  ) =>
    Session is { } session ? session.WritingAsync(document, save, cancellationToken) : save();
}
