namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability of a live store or medium: remove the item's stored
/// data, so the item no longer exists. Core uses it to clear a transient
/// item (<c>.Transient()</c>) after a successful run.
/// </summary>
public interface ISupportsDelete
{
  /// <summary>
  /// <c>true</c> when this store can delete here; an adapter that composes
  /// a medium can only when its medium can.
  /// </summary>
  bool CanDelete { get; }

  /// <summary>Remove the stored data; succeeds when there is none.</summary>
  FlowIO<FlowUnit> Delete();
}
