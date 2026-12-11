using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Catalog item — a typed place where data lives. The "place" archetype
/// of <see cref="INode"/>: refines the umbrella with data operations
/// (<see cref="Load"/>, <see cref="Save"/>, existence) plus an untyped
/// dispatch surface the engine uses to read and
/// write items without naming their element type.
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

  // ── IItem (untyped) default implementations ──

  /// <inheritdoc/>
  Type IItem.DataType => typeof(T);

  /// <inheritdoc/>
  FlowIO<object> IItem.LoadUntyped() => Load().Map(value => (object)value!);

  /// <inheritdoc/>
  FlowIO<FlowUnit> IItem.SaveUntyped(object data) => Save((T)data);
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
/// Untyped item facet. The engine names this when reading inputs and
/// writing outputs in a per-step loop without knowing each item's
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

  /// <summary>Untyped load — boxes the typed value as <see cref="object"/>.</summary>
  FlowIO<object> LoadUntyped();

  /// <summary>Untyped save — unboxes the supplied <see cref="object"/> to the item's element type.</summary>
  FlowIO<FlowUnit> SaveUntyped(object data);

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
  /// True when the underlying storage adapter implements
  /// <see cref="IHasEfficientCount"/> — i.e. a row count is available
  /// without materialising the dataset (a SQL <c>COUNT(*)</c>, a
  /// directory's file count, etc.). Diagnostic providers gate count
  /// calls on this flag so they don't accidentally trigger expensive
  /// load-and-count fallbacks.
  /// </summary>
  bool HasEfficientCount => false;

  /// <summary>
  /// Returns the row count from the underlying storage adapter when
  /// it implements <see cref="IHasEfficientCount"/>. Throws via the
  /// FlowIO failure channel when called on an item whose adapter
  /// doesn't claim the capability — callers should check
  /// <see cref="HasEfficientCount"/> first.
  /// </summary>
  FlowIO<int> GetCountAsync() =>
    FlowIO.Fail<int>(
      new Validation.Runtime.RuntimeError.External(
        "IItem.GetCountAsync",
        new InvalidOperationException(
          "Item's storage adapter does not implement IHasEfficientCount. "
            + "Check IItem.HasEfficientCount before calling GetCountAsync."
        )
      )
    );

  /// <summary>
  /// Returns a leaf fingerprint when this item's storage adapter (or
  /// any storage medium it wraps) implements
  /// <see cref="ISupportsFingerprint"/>; otherwise <c>null</c>. The
  /// framework uses this during pre-flight cache planning — a
  /// <c>null</c> return means "this item cannot participate in the
  /// cache plan" and downstream steps consuming the item are treated
  /// as uncacheable. Adapters return a <see cref="FlowIO{A}"/>
  /// failure (rather than throwing) when fingerprint metadata is
  /// transiently unavailable, so pre-flight can record
  /// "fingerprint unknown" without aborting.
  /// </summary>
  FlowIO<string>? TryGetFingerprint() => null;

  /// <summary>
  /// Returns the bulk-export capability when this item's storage adapter
  /// (or any medium it wraps) implements
  /// <see cref="ISupportsBulkExport"/>; otherwise <c>null</c>. Probed
  /// during pre-flight bulk-transfer rung negotiation — <c>null</c> means
  /// this item cannot be the source of a provider-native transfer, so
  /// negotiation falls back (visibly) to the streaming rung. The probe is
  /// metadata-only; no channel is opened.
  /// </summary>
  ISupportsBulkExport? TryGetBulkExport() => null;

  /// <summary>
  /// Returns the bulk-import capability when this item's storage adapter
  /// (or any medium it wraps) implements
  /// <see cref="ISupportsBulkImport"/>; otherwise <c>null</c>. The
  /// target-side twin of <see cref="TryGetBulkExport"/>: <c>null</c>
  /// means this item cannot receive a provider-native transfer, so
  /// negotiation falls back (visibly) to the streaming rung. The probe is
  /// metadata-only; no channel is opened.
  /// </summary>
  ISupportsBulkImport? TryGetBulkImport() => null;

  /// <summary>
  /// Returns the leftover-staging cleanup when this item's storage adapter
  /// implements <see cref="ISupportsStagedLeftoverCleanup"/> (file storage,
  /// whose hidden staging a crash can leave behind); otherwise <c>null</c>.
  /// Pre-flight calls it on every output item before the run writes.
  /// </summary>
  ISupportsStagedLeftoverCleanup? TryGetStagedLeftoverCleanup() => null;

  /// <summary>
  /// Canonical lowercase identifier for the storage backend an item is
  /// bound to (e.g. <c>"gql"</c>, <c>"http"</c>, <c>"database"</c>,
  /// <c>"memory"</c>, <c>"excel"</c>). <c>null</c> or empty signals the
  /// default file-backed/unspecified case — metadata providers should
  /// render the item with their default shape (cylinder, in Mermaid).
  /// Service-backed kinds (<c>gql</c>, <c>http</c>, <c>database</c>)
  /// signal that the item's data lives behind a runtime service rather
  /// than a static file, so providers can surface a distinct shape
  /// (e.g. stadium) to communicate the difference.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Storage-adapter authors set this on the concrete <c>Item&lt;T&gt;</c>
  /// they build. The Mermaid renderer keys on the value via a small
  /// lookup table; unknown kinds fall back to the default cylinder
  /// shape. The renderer itself never enumerates kinds — Core declares
  /// the slot, storage extensions populate it, providers consume it.
  /// </para>
  /// </remarks>
  string? StorageKind => null;

  /// <summary>
  /// Catalog metadata for this item: the description and custom properties
  /// lifted from the catalog property's
  /// XML doc comment, and the fields of the item's row type with their
  /// authoritative definitions. An item created outside a catalog property
  /// has no description and no custom properties.
  /// </summary>
  ItemMetadata Metadata => CatalogItemMetadata.Of(this);
}
