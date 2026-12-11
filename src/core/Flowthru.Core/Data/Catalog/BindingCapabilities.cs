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
/// <typeparam name="TRow">The row type written.</typeparam>
public interface IStreamingSinkBinding<TRow>
  where TRow : notnull
{
  /// <summary>Build the streaming write for this (resolved) binding.</summary>
  ISupportsStreamingSink<TRow> CreateStreamingSink(BindingContext context);
}

/// <summary>
/// Stages writes: the binding can write a value somewhere it isn't yet
/// visible, then promote or discard it, so a check that fails after the write
/// rolls it back. The capability behind <c>.Staged()</c>. Depends on the
/// format half (it writes whole values), and on a medium half that is an
/// <see cref="IStagingMedium"/>.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public interface IStagedWriteBinding<T>
{
  /// <summary>Build the staged write for this (resolved) binding.</summary>
  ISupportsStagedWrite<T> CreateStagedWrite(BindingContext context);
}

/// <summary>
/// Groups the capabilities of data that never enters .NET: an engine reads or
/// writes it where it lives. It promises nothing by itself; each capability
/// that extends it names the one operation it supports.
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
/// Bulk export: the binding's store can export its rows natively (a
/// provider's <c>COPY … TO</c>) for a bulk transfer.
/// </summary>
public interface IBulkExportBinding : IInPlaceBinding
{
  /// <summary>Build the bulk export for this (resolved) binding.</summary>
  ISupportsBulkExport CreateBulkExport(BindingContext context);
}

/// <summary>
/// Bulk import: the binding's store can import rows natively (a provider's
/// <c>COPY … FROM</c>) for a bulk transfer.
/// </summary>
public interface IBulkImportBinding : IInPlaceBinding
{
  /// <summary>Build the bulk import for this (resolved) binding.</summary>
  ISupportsBulkImport CreateBulkImport(BindingContext context);
}

/// <summary>
/// A medium half that can be written. A promise with no obligation: the live
/// medium's <see cref="IStorageMedium.WriteStream"/> carries it out. A store
/// that writes implements it too, since it fills the medium half itself.
/// </summary>
public interface IWritableMedium { }

/// <summary>
/// A medium half that can stage a write and promote or discard it (a local
/// file's hidden temporary name and rename). A promise with no obligation:
/// the live medium carries it out. A store that stages its writes (a
/// transaction) implements it too, since it fills the medium half itself.
/// </summary>
public interface IStagingMedium : IWritableMedium { }
