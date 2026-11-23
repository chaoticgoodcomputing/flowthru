using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// An item that carries the trait requirements its anchor declared with
/// <c>.Constrain(…)</c>, next to the traits its bound storage actually has,
/// so hermetic pre-flight can compare the two (ADR 0011).
/// </summary>
internal interface IConstrainedItem
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>The requirements declared on the item's anchor.</summary>
  ItemConstraints Constraints { get; }

  /// <summary>The live storage adapter's traits in the selected environment.</summary>
  StorageTraits AdapterTraits { get; }
}
