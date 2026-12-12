namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability: a storage adapter that can write a value without
/// making it visible yet (a temp file then rename, a transaction then commit),
/// so the engine can check what landed before publishing it
/// (<c>AfterWrite</c>). A binding hands it out through its format half's
/// <see cref="Catalog.IStagedWriteBinding{T}"/>, on a medium half that is an
/// <see cref="Catalog.IStagingMedium"/>; the engine stages only then.
/// </summary>
/// <typeparam name="T">The container type the adapter saves.</typeparam>
public interface ISupportsStagedWrite<T>
{
  /// <summary>
  /// <c>true</c> when the store accepts a staged write here; otherwise the
  /// engine saves directly. The binding's type already promises staging, so
  /// this is only the store's own refusal, known once the adapter is built:
  /// an EF Core provider without transactions, or one that retries on
  /// failure, declines.
  /// </summary>
  bool CanStage { get; }

  /// <summary>
  /// Write <paramref name="data"/> where it can be read back but isn't yet
  /// what <see cref="IStorageAdapter{T}.Load"/> returns.
  /// </summary>
  FlowIO<IStagedWrite<T>> Stage(T data);
}

/// <summary>A staged write: readable, then published or discarded exactly once.</summary>
/// <typeparam name="T">The container type that was staged.</typeparam>
public interface IStagedWrite<T>
{
  /// <summary>Read back what was staged, as the store holds it.</summary>
  FlowIO<T> Load();

  /// <summary>Make the staged write the stored data.</summary>
  FlowIO<FlowUnit> Publish();

  /// <summary>Drop the staged write, leaving the stored data as it was.</summary>
  FlowIO<FlowUnit> Discard();
}

/// <summary>
/// Optional capability of a storage medium: write somewhere readable that
/// isn't yet the medium's own location, then publish it there (a sibling temp
/// file renamed over the target). Lets a composed adapter stage writes.
/// </summary>
public interface ISupportsStagedMedium
{
  /// <summary>Reserve a staging location for one write.</summary>
  FlowIO<IStagedMedium> Stage();
}

/// <summary>
/// Optional capability of a storage adapter or medium whose staging lives
/// where a crash can leave it behind (a hidden sibling file): remove what an
/// earlier run staged and never published or discarded. Pre-flight calls it on
/// every output item before the run writes.
/// </summary>
/// <remarks>
/// Runs that share a state lock overlap, so staging beside an output may
/// belong to a run still writing it. Pre-flight passes the time before which
/// no live run wrote anything; staging last written at or after it is kept.
/// </remarks>
public interface ISupportsStagedLeftoverCleanup
{
  /// <summary>
  /// Remove staging an earlier run left behind and last wrote before
  /// <paramref name="writtenBefore"/>; succeeds when there is none.
  /// </summary>
  /// <param name="writtenBefore">
  /// Keep staging last written at or after this time: a live run may still
  /// publish it.
  /// </param>
  FlowIO<FlowUnit> RemoveStagedLeftovers(DateTimeOffset writtenBefore);
}

/// <summary>A medium's staging location, published or discarded exactly once.</summary>
public interface IStagedMedium
{
  /// <summary>The staging location, written and read like any medium.</summary>
  IStorageMedium Medium { get; }

  /// <summary>Replace the medium's data with what was written to <see cref="Medium"/>.</summary>
  FlowIO<FlowUnit> Publish();

  /// <summary>Remove the staging location, leaving the medium's data as it was.</summary>
  FlowIO<FlowUnit> Discard();
}
