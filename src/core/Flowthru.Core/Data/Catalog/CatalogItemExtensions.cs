using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Views derived from a declared <see cref="IItem{T}"/>, for consumers
/// that read its storage some other way than <c>Load()</c>: a streaming
/// read (<see cref="AsStream{TRow}"/>) and the location of its bytes
/// (<see cref="LocateBytes{T}"/>). The item itself is unchanged. Trait
/// requirements are declared on the item anchor with <c>.Constrain</c>, not
/// here.
/// </summary>
public static class CatalogItemExtensions
{
  /// <summary>
  /// Derive a read-only <em>streaming</em> view of a collection item:
  /// <c>IItem&lt;IEnumerable&lt;TRow&gt;&gt;</c> →
  /// <c>IReadOnlyItem&lt;FlowSource&lt;TRow&gt;&gt;</c>. The view's
  /// <c>Load()</c> yields a deferred <see cref="Prelude.FlowSource{TRow}"/>
  /// whose peak read memory is O(batch), not O(file).
  /// </summary>
  /// <remarks>
  /// Read-only because composed streaming <em>writes</em> are out of scope
  /// ([ADR-0008](/src/core/docs/adr/0008-streaming-reads-as-catalog-item-type.md)). Gated to streaming-capable composed formats: calling this on a
  /// direct adapter (EFCore, Sheets, GQL) or a non-streaming format throws at
  /// wire-up — a design-time error, never a silent O(file) materialise.
  /// </remarks>
  public static IReadOnlyItem<FlowSource<TRow>> AsStream<TRow>(this IItem<IEnumerable<TRow>> item)
    where TRow : notnull
  {
    if (item is null)
      throw new ArgumentNullException(nameof(item));

    var adapter = ResolveStorageAdapter(item);

    if (adapter is not ISupportsStreamingView<TRow> streamable || !streamable.SupportsStreaming)
    {
      throw new ArgumentException(
        $"AsStream() requires item '{item.Label}' to be backed by a streaming-capable composed "
          + $"format (an IFormatStreamReader<{typeof(TRow).Name}>). Its adapter "
          + $"({adapter?.GetType().Name ?? "none"}) does not support streaming reads — direct "
          + "adapters (EFCore, Sheets, GQL) and non-streaming formats cannot stream. Use the "
          + "eager item, or a streaming-capable format.",
        nameof(item)
      );
    }

    return new StreamingItem<TRow>(item.Label, streamable, item);
  }

  /// <summary>
  /// Demand the <em>byte location</em> of a catalog item: where the item's
  /// bytes live — a local file path or a remote URI plus access handoff —
  /// without loading rows. The seam for consumers that read the storage
  /// natively (an embedded engine, a bulk copier) rather than through
  /// <c>Load()</c>.
  /// </summary>
  /// <remarks>
  /// Gated to byte-addressable adapters: demanding the location of an item
  /// backed by a direct adapter (EFCore, Sheets, GQL), in-memory storage,
  /// or a non-addressable medium throws at wire-up — a loud error naming
  /// the item, never a silent fallback that materialises rows. The returned effect is
  /// deferred: running it resolves the location and — for a remote
  /// location — mints the access handoff through the medium's gateway.
  /// </remarks>
  public static FlowIO<ByteLocation> LocateBytes<T>(this IItem<T> item)
  {
    if (item is null)
      throw new ArgumentNullException(nameof(item));

    var adapter = ResolveStorageAdapter(item);

    if (adapter is not ISupportsByteLocation { IsAddressable: true } addressable)
    {
      throw new ArgumentException(
        $"LocateBytes() requires item '{item.Label}' to be backed by a byte-addressable "
          + $"adapter (a composed format over a file or object medium). Its adapter "
          + $"({adapter?.GetType().Name ?? "none"}) cannot report where its bytes live — "
          + "direct adapters (EFCore, Sheets, GQL) and in-memory storage have no byte "
          + "location. Read the item through Load() instead.",
        nameof(item)
      );
    }

    return addressable.LocateBytes();
  }

  /// <summary>
  /// Best-effort extraction of the underlying <see cref="IStorageAdapter{T}"/>
  /// from a catalog item. Recognises <see cref="Item{T}"/>; falls back to
  /// <c>null</c> for custom <see cref="IItem{T}"/> implementations that
  /// don't expose an adapter.
  /// </summary>
  private static IStorageAdapter<T>? ResolveStorageAdapter<T>(IItem<T> item) =>
    item is Item<T> standard ? standard.Storage : null;
}
