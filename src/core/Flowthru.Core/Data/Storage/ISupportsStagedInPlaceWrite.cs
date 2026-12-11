namespace Flowthru.Data.Storage;

// Staged in-place writes: an engine writes an item's stored data directly (a
// native COPY, an embedded engine's output file), into a stage Core reserved.
// Core reads the stage back to judge the item's write checks, then publishes
// or discards it, so failing data is never visible. An adapter that can't
// stage an engine's write doesn't implement these; its in-place writes can't
// honor BeforeWrite checks, and an explicit BeforeWrite fails pre-flight.

/// <summary>
/// Optional capability: reserve a staging location for bytes an engine writes
/// in place (a hidden sibling file), readable through the item's format and
/// published by a rename.
/// </summary>
/// <typeparam name="T">The item's container type, what the stage reads back as.</typeparam>
public interface ISupportsStagedByteLocation<T>
{
  /// <summary>Reserve a staging location for one engine write.</summary>
  FlowIO<IStagedByteLocation<T>> StageBytes();
}

/// <summary>
/// A staging location an engine writes bytes into: where the bytes go, what
/// they read back as, then published or discarded exactly once.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public interface IStagedByteLocation<T> : IStagedWrite<T>
{
  /// <summary>Where the engine writes the staged bytes.</summary>
  FlowIO<ByteLocation> LocateBytes();
}

/// <summary>
/// Optional capability: receive a native bulk import (a provider's
/// <c>COPY … FROM</c>) without publishing it, so Core can read what landed and
/// judge it before the import takes effect (a transaction left open until the
/// checks pass).
/// </summary>
/// <typeparam name="T">The item's container type, what the stage reads back as.</typeparam>
public interface ISupportsStagedBulkImport<T> : ISupportsBulkImport
{
  /// <summary>
  /// Open the writable byte channel of a staged import. Called only at
  /// transfer runtime. The caller writes the payload, calls
  /// <see cref="StagedBulkImportChannel{T}.StageAsync"/> once on success, and
  /// disposes the channel on every path; disposal without staging aborts the
  /// import.
  /// </summary>
  FlowIO<StagedBulkImportChannel<T>> OpenStagedBulkImport();
}

/// <summary>
/// The byte channel of a staged bulk import: an ordinary write-only
/// <see cref="Stream"/>, plus <see cref="StageAsync"/>, which finishes the
/// payload and hands back the staged import instead of publishing it.
/// </summary>
/// <remarks>
/// Disposal without a successful <see cref="StageAsync"/> aborts the import,
/// as for <see cref="BulkImportChannel"/>. After it, the returned
/// <see cref="IStagedWrite{T}"/> owns whatever holds the import open (a
/// transaction), and disposing the channel leaves it alone.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public abstract class StagedBulkImportChannel<T> : Stream
{
  /// <summary>
  /// Finish the payload after every byte was written, leaving the import
  /// staged: readable through the returned write, and published or discarded
  /// exactly once. Called at most once.
  /// </summary>
  public abstract ValueTask<IStagedWrite<T>> StageAsync(CancellationToken cancellationToken);
}
