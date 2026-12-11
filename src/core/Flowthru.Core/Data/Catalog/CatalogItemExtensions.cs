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
  /// whose peak read memory is one batch, not the whole value.
  /// </summary>
  /// <remarks>
  /// <para>
  /// The item's declaration must opt in with <c>.Streamable()</c>, which makes
  /// the compiler check that every binding streams. Calling it on an item
  /// whose declaration didn't opt in is a design-time error (FT1414), with a
  /// fix that adds the opt-in.
  /// </para>
  /// <para>
  /// An item built directly from an adapter has no declaration; it streams
  /// when its adapter does. The view is read-only: write through the item.
  /// </para>
  /// </remarks>
  /// <exception cref="InvalidOperationException">
  /// The item can't stream: its declaration didn't opt into <c>.Streamable()</c>
  /// (only reachable when FT1414 couldn't see the declaration), or it was
  /// built from an adapter that doesn't stream.
  /// </exception>
  public static IReadOnlyItem<FlowSource<TRow>> AsStream<TRow>(this IItem<IEnumerable<TRow>> item)
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    var view = item switch
    {
      Item<IEnumerable<TRow>> { Capabilities: { } capabilities } => capabilities.Get<
        ISupportsStreamingView<TRow>
      >(ItemCapability.Streamable)
        ?? throw new InvalidOperationException(
          $"Item '{item.Label}' isn't declared .Streamable(), so it has no .AsStream() view. "
            + "Add .Streamable() to its declaration, before .Bind(…)."
        ),
      Item<IEnumerable<TRow>> direct => StreamingViews.Of<TRow>(direct.Storage)
        ?? throw new InvalidOperationException(
          $"Item '{item.Label}' was built from a {direct.Storage.GetType().Name}, which doesn't "
            + "stream reads. Declare the item in a catalog with .Streamable(), or read it whole."
        ),
      _ => throw new InvalidOperationException(
        $"Item '{item.Label}' is a {item.GetType().Name}, which has no .AsStream() view."
      ),
    };
    return new StreamingItem<TRow>(item.Label, view, item);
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
