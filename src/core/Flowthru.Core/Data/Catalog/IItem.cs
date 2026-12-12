using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Catalog item — a typed place where data lives. The "place" archetype
/// of <see cref="INode"/>: refines the umbrella with data operations
/// (<see cref="Load"/>, <see cref="Save"/>, existence) on top of the untyped
/// <see cref="IItem"/> the engine walks.
/// </summary>
/// <typeparam name="T">
/// The data type stored at this item. Cardinality is encoded in <c>T</c>
/// itself: <c>IEnumerable&lt;TRow&gt;</c> for collections, <c>TRow</c>
/// directly for singletons.
/// </typeparam>
public interface IItem<T> : IItem
{
  /// <summary>Loads data from the underlying storage.</summary>
  FlowIO<T> Load();

  /// <summary>Saves data into the underlying storage.</summary>
  FlowIO<FlowUnit> Save(T data);
}

/// <summary>
/// Marker interface for catalog items whose <see cref="IItem{T}.Save"/>
/// always fails — i.e. items that participate in flows only as inputs.
/// Configuration storage is the canonical case (an item bound with
/// <c>.Bind(b =&gt; b.FromConfiguration()…)</c> refuses writes); any
/// catalog item whose backing source is logically read-only (a remote
/// service status feed, a frozen reference table, etc.) may opt in by
/// implementing this interface.
/// </summary>
/// <remarks>
/// <para>
/// The marker exists so the framework can reject misuse at the earliest
/// possible error phase. Source-gen diagnostic <c>FT1102</c> fires at
/// build time when an item declaring this interface is passed to the
/// <c>outputs:</c> position of a <c>FlowBuilder.AddStep</c> call,
/// turning what would otherwise be a runtime failure into a red
/// squiggle. See <c>docs/scratch/smart-caching-and-slicing/phase-5-config-as-catalog.md</c>.
/// </para>
/// <para>
/// Implementers should also override <see cref="IItem{T}.Save"/> to
/// return a deterministic failure (typically a
/// <see cref="RuntimeError.External"/> wrapping an
/// <see cref="InvalidOperationException"/>) so direct invocation
/// outside the framework's wiring path still fails fast.
/// </para>
/// </remarks>
/// <typeparam name="T">The data type stored at this item.</typeparam>
public interface IReadOnlyItem<T> : IItem<T> { }

/// <summary>
/// Untyped item facet. The engine names this when it walks a step's inputs
/// and outputs (pre-flight, caching, metadata) without knowing each item's
/// element type.
/// </summary>
/// <remarks>
/// End users never name <see cref="IItem"/> directly — they hold
/// <see cref="IItem{T}"/> instances. This umbrella exists so the engine
/// can iterate over a step's <c>Inputs</c>/<c>Outputs</c> uniformly.
/// </remarks>
public interface IItem : INode
{
  /// <summary>The runtime type of the value this item holds.</summary>
  Type DataType { get; }

  /// <summary>True if data currently exists at this item.</summary>
  FlowIO<bool> Exists();

  /// <summary>
  /// Which checks this use of the item carries, and how it touches the
  /// stored data: what Core reads to decide how each check is honored
  /// (<see cref="Quality.CheckHonoring"/>). A view, such as
  /// <c>.AsStream()</c>, gives its origin item's checks with its own access
  /// path. An item that declares no checks gives
  /// <see cref="Quality.ItemChecking.None"/>.
  /// </summary>
  /// <remarks>
  /// Required, with no default, so a new kind of item or view decides it
  /// explicitly. Implement it explicitly
  /// (<c>ItemChecking IItem.Checking =&gt; …</c>): it's for Core, not for
  /// Flow Developers.
  /// </remarks>
  Quality.ItemChecking Checking { get; }

  /// <summary>
  /// What the item's storage can do beyond loading and saving: a fingerprint,
  /// an efficient count, bulk export and import, leftover staging cleanup and
  /// its kind. An item over an adapter gives <see cref="StorageFacets.Of"/>
  /// of it; a view gives its origin item's; an item with no storage of its
  /// own gives <see cref="StorageFacets.None"/>. Read it through
  /// <see cref="ItemExtensions"/> (<c>item.TryGetFingerprint()</c>,
  /// <c>item.StorageKind()</c>, …).
  /// </summary>
  /// <remarks>
  /// Required, with no default, so a new kind of item or view decides it
  /// explicitly. Implement it explicitly
  /// (<c>StorageFacets IItem.StorageFacets =&gt; …</c>): it's for Core and
  /// extensions, not for Flow Developers.
  /// </remarks>
  StorageFacets StorageFacets { get; }
}
