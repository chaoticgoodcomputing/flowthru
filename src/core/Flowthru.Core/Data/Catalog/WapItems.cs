namespace Flowthru.Data.Catalog;

/// <summary>
/// What Core reads about an item's part in write-audit-publish without
/// knowing its type: its staging item, the item a staging item publishes to,
/// and whether it is transient.
/// </summary>
internal interface IWapItem
{
  /// <summary>The item's staging item; <c>null</c> when it has none.</summary>
  IItem? StagingItem { get; }

  /// <summary>The item this staging item publishes to; <c>null</c> unless it is one.</summary>
  IItem? PublishesTo { get; }

  /// <summary><c>true</c> when the item is cleared after a run that succeeds.</summary>
  bool IsTransient { get; }

  /// <summary><c>true</c> when the item's store can delete what it stores.</summary>
  bool CanDelete { get; }

  /// <summary>The name of the store behind the item, for messages.</summary>
  string StoreName { get; }

  /// <summary>Delete what the item stores (clearing a transient item).</summary>
  FlowIO<FlowUnit> Delete();

  /// <summary>This staging item and the item it publishes to, typed.</summary>
  Flow.PublishPair PublishPair();
}

/// <summary>
/// What Core reads about provisioning an item without knowing its type: the
/// store's <see cref="Storage.ISupportsProvisioning"/>, when it has one.
/// </summary>
internal interface IProvisionedItem
{
  /// <summary>The item's store, as provisioning sees it; <c>null</c> when it can't provision.</summary>
  Storage.ISupportsProvisioning? Provisioning { get; }

  /// <summary>The name of the store behind the item, for messages and records.</summary>
  string StoreName { get; }
}

/// <summary>Write-audit-publish helpers over untyped items.</summary>
internal static class WapItems
{
  /// <summary>The label of <paramref name="label"/>'s staging item.</summary>
  public static string StagingLabel(string label) => $"{label}.Staging";

  /// <summary>
  /// The declared item behind <paramref name="item"/>: itself, or the item a
  /// view (<c>.InPlace()</c>, <c>.AsStream()</c>, a transfer endpoint) stands for.
  /// </summary>
  public static IWapItem? Declared(IItem item) =>
    item as IWapItem ?? item.Checking.Declared as IWapItem;
}

/// <summary>
/// A binding Core can derive a staging binding from: a file binding whose
/// medium half, or a store that, is an <see cref="IStageableBinding{TSelf}"/>.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
internal interface IDerivesStaging<T>
  where T : notnull
{
  /// <summary>The staging item's binding, or <c>null</c> when this binding can't derive one.</summary>
  IBinding<T>? DeriveStaging();
}
