namespace Flowthru.Data.Catalog;

/// <summary>
/// An item whose value Core holds in memory, the same instance for every step
/// that reads it, and can let go of once a run is done with it. Items bound
/// anywhere else read their store afresh for each step, so there is nothing to
/// let go of.
/// </summary>
internal interface IReleasableItem
{
  /// <summary><c>true</c> when the item's value lives in memory.</summary>
  bool HoldsValueInMemory { get; }

  /// <summary>
  /// Drop the value; a later read fails with <paramref name="why"/> until the
  /// item is written again. A no-op unless <see cref="HoldsValueInMemory"/>.
  /// </summary>
  void Release(string why);
}
