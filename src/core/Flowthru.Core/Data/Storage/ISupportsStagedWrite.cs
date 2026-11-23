namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability: a storage adapter that can write a value without
/// making it visible yet (a temp file then rename, a transaction then commit),
/// so the engine can check what landed before promoting it (ADR 0013's
/// <c>AfterWrite</c>). The engine stages only when the item's binding reports
/// <see cref="Catalog.BindingTraits.StagesWrites"/>.
/// </summary>
/// <typeparam name="T">The container type the adapter saves.</typeparam>
public interface ISupportsStagedWrite<T>
{
  /// <summary>
  /// Write <paramref name="data"/> where it can be read back but isn't yet
  /// what <see cref="IStorageAdapter{T}.Load"/> returns.
  /// </summary>
  FlowIO<IStagedWrite<T>> Stage(T data);
}

/// <summary>A staged write: readable, then promoted or discarded exactly once.</summary>
/// <typeparam name="T">The container type that was staged.</typeparam>
public interface IStagedWrite<T>
{
  /// <summary>Read back what was staged, as the store holds it.</summary>
  FlowIO<T> Load();

  /// <summary>Make the staged write the stored data.</summary>
  FlowIO<FlowUnit> Promote();

  /// <summary>Drop the staged write, leaving the stored data as it was.</summary>
  FlowIO<FlowUnit> Discard();
}
