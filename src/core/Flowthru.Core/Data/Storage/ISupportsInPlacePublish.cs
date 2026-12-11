namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability of a live store or medium: make a staging item's data
/// its own in one operation, without copying it through anything (a rename
/// on one filesystem, a pointer move). Built by a binding's
/// <see cref="Catalog.IInPlacePublishBinding"/>; Core publishes a staging
/// item this way when both ends have it and they pair.
/// </summary>
public interface ISupportsInPlacePublish
{
  /// <summary>
  /// <c>true</c> when <paramref name="staging"/> can be published here in
  /// place: the same kind of store, somewhere this one can take it from (the
  /// same volume). Decided from the two descriptions, with no I/O, so
  /// pre-flight can report it.
  /// </summary>
  bool CanPublishInPlaceFrom(ISupportsInPlacePublish staging);

  /// <summary>
  /// Replace this location's data with <paramref name="staging"/>'s, in
  /// place. The staging location's data moves: afterwards it no longer holds
  /// it. Called only when <see cref="CanPublishInPlaceFrom"/> said yes.
  /// </summary>
  FlowIO<FlowUnit> PublishInPlaceFrom(ISupportsInPlacePublish staging);
}
