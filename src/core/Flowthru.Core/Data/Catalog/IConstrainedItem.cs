namespace Flowthru.Data.Catalog;

/// <summary>
/// An item that carries the restrictions its anchor declared
/// (<c>.ReadOnly()</c>, <c>.WriteOnly()</c>, …), so hermetic pre-flight can
/// compare them with what the flow does with it. Views give their origin's.
/// </summary>
internal interface IConstrainedItem
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>The restrictions declared on the item's anchor.</summary>
  ItemConstraints Constraints { get; }
}
