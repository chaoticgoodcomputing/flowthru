using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

// Binding capabilities: what a binding can do, typed so the compiler checks
// it. A Catalog Developer opts an item into a capability on its anchor
// (.Streamable(), .Staged(), …), and every Bind arm must then convert to a
// binding whose format half and medium half carry the interfaces below.
//
// Each interface is implemented by whatever fills the half the capability
// depends on: a file format (FileFormat), a medium (Medium), or a store
// (StoreBinding), which fills both halves itself. Obligations are typed
// adapter factories over a resolved BindingContext; a file format reads the
// live medium its file binding built from BindingContext.Medium.

/// <summary>
/// Streams reads: the binding can hand out its rows as a
/// <see cref="Prelude.FlowSource{TRow}"/> whose peak memory is one batch, not
/// the whole value. The capability behind <c>.Streamable()</c> and the
/// <c>.AsStream()</c> view. Depends on the format half.
/// </summary>
/// <typeparam name="TRow">The row type streamed.</typeparam>
public interface IStreamableBinding<TRow>
  where TRow : notnull
{
  /// <summary>
  /// Build the streaming read for this (resolved) binding. Like
  /// <see cref="IBinding{T}.CreateAdapter"/>, it may resolve services but
  /// performs no I/O until the returned view's source is run.
  /// </summary>
  ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context);
}

/// <summary>
/// Streams writes: the binding can take its rows batch by batch through an
/// <see cref="Prelude.IFlowSink{TRow}"/>. The capability behind
/// <c>.StreamingSink()</c>. Depends on the format half, and on a medium half
/// that is an <see cref="IWritableMedium"/>.
/// </summary>
/// <remarks>A format that streams writes can be written (<see cref="IWritableFormat"/>).</remarks>
/// <typeparam name="TRow">The row type written.</typeparam>
public interface IStreamingSinkBinding<TRow> : IWritableFormat
  where TRow : notnull
{
  /// <summary>Build the streaming write for this (resolved) binding.</summary>
  ISupportsStreamingSink<TRow> CreateStreamingSink(BindingContext context);
}

/// <summary>
/// Stages writes: the binding can write a value somewhere it isn't yet
/// visible, then publish or discard it, so a check that fails after the write
/// rolls it back. Depends on the format half (it writes whole values), and on
/// a medium half that is an <see cref="IStagingMedium"/>.
/// </summary>
/// <remarks>
/// This staging is invisible to Catalog Developers: a binding whose halves
/// have both stages its writes, and Core drives it (stage, check, then
/// publish or discard). An item with a staging item (<c>.Staged()</c>) doesn't
/// use it for a step's write, since the staging item already keeps the write
/// out of sight. When the medium half is also an
/// <see cref="IByteAddressableBinding"/>, a write staged this way can give an
/// engine the stage's location (<see cref="Storage.ISupportsStagedByteLocation{T}"/>),
/// so an engine's in-place write is staged too.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public interface IStagedWriteBinding<T> : IWritableFormat
{
  /// <summary>Build the staged write for this (resolved) binding.</summary>
  ISupportsStagedWrite<T> CreateStagedWrite(BindingContext context);
}

/// <summary>
/// Groups the capabilities of data that never enters .NET: an engine reads or
/// writes it where it lives. It promises nothing by itself; each capability
/// that extends it names the one operation it supports. An item opted into
/// any of them has the in-place view, <c>item.InPlace()</c>, and each
/// operation on that view demands exactly the capability it needs.
/// </summary>
public interface IInPlaceBinding { }

/// <summary>
/// Byte-addressable: the binding can say where its bytes live (a local file,
/// or a remote URI plus an access handoff) without loading rows, so an engine
/// can read or write them natively. The capability behind
/// <c>.ByteAddressable()</c>. Depends on the medium half.
/// </summary>
public interface IByteAddressableBinding : IInPlaceBinding
{
  /// <summary>Build the byte locator for this (resolved) binding.</summary>
  ISupportsByteLocation CreateByteLocation(BindingContext context);
}

/// <summary>
/// A format half that says how it encodes its bytes: every file format and
/// every store. An item's byte-addressable view carries it
/// (<see cref="InPlaceView{T}.ByteEncoding"/>); a format half without it is
/// <see cref="ByteEncoding.Opaque"/>.
/// </summary>
internal interface IDeclaresByteEncoding
{
  /// <summary>How the half encodes its bytes.</summary>
  ByteEncoding ByteEncoding { get; }
}

/// <summary>
/// Bulk export: the binding's store can export its rows natively (a
/// provider's <c>COPY … TO</c>) for a bulk transfer. The capability behind
/// <c>.BulkExportable()</c>. Depends on the medium half.
/// </summary>
public interface IBulkExportBinding : IInPlaceBinding
{
  /// <summary>Build the bulk export for this (resolved) binding.</summary>
  ISupportsBulkExport CreateBulkExport(BindingContext context);
}

/// <summary>
/// Bulk import: the binding's store can import rows natively (a provider's
/// <c>COPY … FROM</c>) for a bulk transfer. The capability behind
/// <c>.BulkImportable()</c>. Depends on the medium half.
/// </summary>
public interface IBulkImportBinding : IInPlaceBinding
{
  /// <summary>Build the bulk import for this (resolved) binding.</summary>
  ISupportsBulkImport CreateBulkImport(BindingContext context);
}

/// <summary>
/// Staged bulk import: the store can hold a native import unpublished (a
/// transaction left open) while Core reads it back and judges the item's
/// write checks, then publish or discard it. With it, an in-place transfer
/// honors the target's <c>BeforeWrite</c> checks; without it, they can't run
/// before the import takes effect. Depends on the medium half.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public interface IStagedBulkImportBinding<T> : IBulkImportBinding
{
  /// <summary>Build the staged bulk import for this (resolved) binding.</summary>
  ISupportsStagedBulkImport<T> CreateStagedBulkImport(BindingContext context);
}

/// <summary>
/// Deletable: the binding's store can remove what it stores, so the item no
/// longer exists. The capability behind <c>.Transient()</c>, which Core uses
/// to clear the item after a run that succeeds. Depends on the medium half
/// (a store, which fills both halves, deletes for itself).
/// </summary>
public interface IDeletableBinding
{
  /// <summary>
  /// Build the delete for this (resolved) binding: it removes the data at the
  /// place the binding describes, the same data its adapter reads and writes.
  /// Like <see cref="IBinding{T}.CreateAdapter"/>, it may resolve services but
  /// performs no I/O until the returned delete runs.
  /// </summary>
  ISupportsDelete CreateDelete(BindingContext context);
}

/// <summary>
/// A medium half that can be written. A promise with no obligation: the live
/// medium's <see cref="IStorageMedium.WriteStream"/> carries it out. A store
/// that writes implements it too, since it fills the medium half itself.
/// </summary>
/// <remarks>
/// A step may write an item only when, in every environment, its binding's
/// medium half is writable and its format half is an
/// <see cref="IWritableFormat"/>. The build reports a step that writes one
/// that isn't (FT1425), and pre-flight refuses it (FT3013).
/// </remarks>
public interface IWritableMedium { }

/// <summary>
/// A format half that can be written: it turns values into bytes, not only
/// bytes into values. A promise with no obligation: the format's adapter
/// carries it out. A store that writes implements it too, since it fills the
/// format half itself; a store that only reads (a GraphQL query) doesn't.
/// </summary>
/// <remarks>
/// A step may write an item only when, in every environment, its binding's
/// format half is writable and its medium half is an
/// <see cref="IWritableMedium"/>. The build reports a step that writes one
/// that isn't (FT1425), and pre-flight refuses it (FT3013) where the build
/// couldn't read the declaration.
/// </remarks>
public interface IWritableFormat { }

/// <summary>
/// A medium half whose data outlives the run: a file, an object store, a
/// database. The capability behind <c>.Persistent()</c>. A promise with no
/// obligation. An in-memory binding has no medium half, so it can never
/// satisfy it. A store that persists implements it too, since it fills the
/// medium half itself.
/// </summary>
public interface IPersistentMedium { }

/// <summary>
/// A medium half that can stage a write and publish or discard it (a local
/// file's hidden temporary name and rename). A promise with no obligation:
/// the live medium carries it out. A store that stages its writes (a
/// transaction) implements it too, since it fills the medium half itself.
/// </summary>
public interface IStagingMedium : IWritableMedium { }

/// <summary>
/// Stageable: the binding can derive the binding of its item's staging item,
/// somewhere a write stays out of sight until Core publishes it (a hidden
/// sibling directory, a staging schema, another store altogether). The
/// capability behind <c>.Staged()</c> with no argument. Depends on the medium
/// half; a store, which fills both halves, derives for itself.
/// </summary>
/// <remarks>
/// <para>
/// The extension decides where its items stage; Core has no opinion. The
/// staging binding may be the same kind of binding elsewhere, the same
/// format on another medium (<see cref="StagingRequest{T}.OnMedium{TMedium}"/>),
/// or any other binding of the item's type. Core publishes whatever pair
/// results on the best rung both sides support.
/// </para>
/// <para>
/// The derivation is a description, like the binding it comes from: no I/O,
/// no services. Core derives it from the binding the selected environment
/// resolved (after configuration overrides), so every
/// environment's binding derives its own staging binding. Configuration
/// under the staging item's label (<c>Orders.Staging</c>) then overrides the
/// derived binding's values, and a derived local path stays on the item's
/// root.
/// </para>
/// </remarks>
public interface IStageableBinding
{
  /// <summary>
  /// The staging item's binding for <paramref name="item"/>, whose binding
  /// has this half. It must not be the item's own place: a write there would
  /// be visible.
  /// </summary>
  /// <typeparam name="T">The item's container type.</typeparam>
  /// <param name="item">The item to stage, with its resolved binding.</param>
  IBinding<T> DeriveStaging<T>(StagingRequest<T> item)
    where T : notnull;
}

/// <summary>
/// Publishes natively: the binding's store can copy a staging item's data
/// into itself with its own machinery (a same-database
/// <c>INSERT … SELECT</c>), so the rows never pass through .NET. Core tries
/// it after an in-place commit and before a bulk export into a bulk import.
/// Depends on the medium half.
/// </summary>
public interface INativePublishBinding
{
  /// <summary>Build the native publish for this (resolved) binding.</summary>
  ISupportsNativePublish CreateNativePublish(BindingContext context);
}

/// <summary>
/// Publishes in place: the binding's store can make a staging item's data
/// its own without copying it (a rename on one filesystem, a pointer move),
/// the first rung Core tries when it publishes a staging item. Depends on
/// the medium half.
/// </summary>
public interface IInPlacePublishBinding
{
  /// <summary>Build the in-place publish for this (resolved) binding.</summary>
  ISupportsInPlacePublish CreateInPlacePublish(BindingContext context);
}
