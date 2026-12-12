namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability of a live store: copy a staging item's data over its
/// own with the store's own machinery (a same-database
/// <c>INSERT … SELECT</c>), so the data never passes through .NET. Built by a
/// binding's <see cref="Catalog.INativePublishBinding"/>; Core publishes a
/// staging item this way when both ends have it and they pair, and the item
/// overwrites what it holds.
/// </summary>
/// <remarks>
/// The copy is staged: <see cref="StagePublishFrom"/> makes it out of sight
/// (inside a transaction left open), and Core publishes or discards it, so a
/// step publishing several items prepares all of them before publishing any.
/// Unlike an in-place publish, the staging store keeps its data.
/// </remarks>
public interface ISupportsNativePublish
{
  /// <summary>
  /// <c>true</c> when this store can copy <paramref name="staging"/>'s data
  /// natively: the same kind of store, reachable from this one (the same
  /// database), holding data of the same shape somewhere else. Decided from
  /// the two descriptions, with no I/O, so pre-flight can report it.
  /// </summary>
  bool CanPublishNativelyFrom(ISupportsNativePublish staging);

  /// <summary>
  /// Replace this store's data with a copy of <paramref name="staging"/>'s,
  /// out of sight until the returned publish is published. Called only when
  /// <see cref="CanPublishNativelyFrom"/> said yes.
  /// </summary>
  FlowIO<IStagedPublish> StagePublishFrom(ISupportsNativePublish staging);
}

/// <summary>A staged publish: made, not yet visible, then published or discarded exactly once.</summary>
public interface IStagedPublish
{
  /// <summary>Make the copied data the store's own.</summary>
  FlowIO<FlowUnit> Publish();

  /// <summary>Drop the copy, leaving the store's data as it was.</summary>
  FlowIO<FlowUnit> Discard();
}
