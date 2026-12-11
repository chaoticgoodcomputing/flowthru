using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Views derived from a declared <see cref="IItem{T}"/>, for consumers
/// that reach its storage some other way than <c>Load()</c>: a streaming
/// read (<see cref="AsStream{TRow}"/>), an engine working on the stored
/// data in place (<see cref="InPlace{T}"/>), and the item's staging item
/// (<see cref="Staging{T}"/>). The item itself is unchanged. Trait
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
  /// Derive the <em>in-place</em> view of a catalog item: a handle an engine
  /// uses to read or write the item's stored data where it lives, without
  /// loading rows into .NET. Pass it to an engine-side step, such as
  /// <c>AddBulkTransfer(source.InPlace(), target.InPlace())</c> or a DuckDB
  /// transform.
  /// </summary>
  /// <remarks>
  /// <para>
  /// The item's declaration must opt into an in-place capability:
  /// <c>.ByteAddressable()</c>, <c>.BulkExportable()</c> or
  /// <c>.BulkImportable()</c>. Each operation on the view demands the one it
  /// needs, and calling the view, or passing it where an operation needs a
  /// capability the declaration lacks, is a design-time error (FT1414), with
  /// a fix that adds the opt-in.
  /// </para>
  /// <para>
  /// An item built directly from an adapter has no declaration; its view has
  /// the in-place capabilities its adapter implements.
  /// </para>
  /// </remarks>
  /// <exception cref="InvalidOperationException">
  /// The item has no in-place capability: its declaration opts into none (only
  /// reachable when FT1414 couldn't see the declaration), or it was built from
  /// an adapter that has none.
  /// </exception>
  public static InPlaceView<T> InPlace<T>(this IItem<T> item)
    where T : notnull => InPlaceView<T>.Of(item);

  /// <summary>
  /// The item's <em>staging item</em>: where a step's write to the item lands
  /// first, so the item's checks can audit it before Core publishes it to the
  /// item. A step that writes the item already writes its staging item; read
  /// it, or hand its in-place view to an engine
  /// (<c>catalog.Orders.Staging().InPlace()</c>), when a step needs to.
  /// </summary>
  /// <remarks>
  /// <para>
  /// The item's declaration must opt in with <c>.Staged()</c> (or
  /// <c>.Staged(b =&gt; …)</c>). Calling it on an item whose declaration
  /// didn't is a design-time error (FT1414), with a fix that adds the opt-in.
  /// </para>
  /// <para>
  /// The staging item's label is the item's with <c>.Staging</c> appended
  /// (<c>Orders.Staging</c>). It carries the item's checks, which audit what is
  /// written to it.
  /// </para>
  /// </remarks>
  /// <exception cref="InvalidOperationException">
  /// The item has no staging item: its declaration doesn't opt into
  /// <c>.Staged()</c> (only reachable when FT1414 couldn't see the
  /// declaration), or it wasn't declared in a catalog.
  /// </exception>
  public static IItem<T> Staging<T>(this IItem<T> item)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item is Item<T> { StagingItem: { } staging }
      ? staging
      : throw new InvalidOperationException(
        $"Item '{item.Label}' isn't declared .Staged(), so it has no staging item. Add "
          + ".Staged() (or .Staged(b => …)) to its declaration, before .Bind(…)."
      );
  }
}
