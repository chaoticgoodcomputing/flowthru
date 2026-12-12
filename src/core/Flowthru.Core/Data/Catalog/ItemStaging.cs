using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The staging a declared item's binding offers internally, hidden from
/// Catalog Developers: read from the capability interfaces on the
/// binding's two halves, so it is evidence of the binding's type, not a flag
/// its adapter reports. Core stages a write with it when a check must judge
/// what was written before it takes effect.
/// </summary>
/// <remarks>
/// <para>
/// A binding stages a step's write when its format half is an
/// <see cref="IStagedWriteBinding{T}"/> and its medium half an
/// <see cref="IStagingMedium"/>. It stages bytes an engine writes in place when
/// that staged write also locates its stage
/// (<see cref="ISupportsStagedByteLocation{T}"/>) on a byte-addressable
/// medium half. It stages a native bulk import when its medium half is an
/// <see cref="IStagedBulkImportBinding{T}"/>.
/// </para>
/// <para>
/// The selected environment's binding decides. A staging item
/// (<c>.Staged()</c>) offers none of these for its own writes: it already
/// keeps a write out of sight, so the explicit staging wins. It offers only
/// what publishing reads: its in-place and native publishes
/// (<see cref="IInPlacePublishBinding"/>, <see cref="INativePublishBinding"/>)
/// and its native bulk export and import (<see cref="IBulkExportBinding"/>,
/// <see cref="IBulkImportBinding"/>), as does the item it publishes to. Core
/// picks the publish rung itself, so these are read from the halves' types,
/// with no opt-in.
/// Each capability is built on first use, over the binding's live medium.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
internal sealed class ItemStaging<T>
{
  private readonly Lazy<ISupportsStagedWrite<T>?> _write;
  private readonly Lazy<ISupportsStagedByteLocation<T>?> _bytes;
  private readonly Lazy<ISupportsStagedBulkImport<T>?> _bulkImport;
  private readonly Lazy<ISupportsInPlacePublish?> _inPlacePublish;
  private readonly Lazy<ISupportsNativePublish?> _nativePublish;
  private readonly Lazy<ISupportsBulkExport?> _publishExport;
  private readonly Lazy<ISupportsBulkImport?> _publishImport;

  /// <summary>No staging: an item built from an adapter, or a binding without halves.</summary>
  public static ItemStaging<T> None { get; } = new(null, null, null, null, null, null, null);

  internal ItemStaging(
    Func<ISupportsStagedWrite<T>?>? write,
    Func<ISupportsStagedByteLocation<T>?>? bytes,
    Func<ISupportsStagedBulkImport<T>?>? bulkImport,
    Func<ISupportsInPlacePublish?>? inPlacePublish,
    Func<ISupportsNativePublish?>? nativePublish,
    Func<ISupportsBulkExport?>? publishExport,
    Func<ISupportsBulkImport?>? publishImport
  )
  {
    _write = new(write ?? (() => null));
    _bytes = new(bytes ?? (() => null));
    _bulkImport = new(bulkImport ?? (() => null));
    _inPlacePublish = new(inPlacePublish ?? (() => null));
    _nativePublish = new(nativePublish ?? (() => null));
    _publishExport = new(publishExport ?? (() => null));
    _publishImport = new(publishImport ?? (() => null));
  }

  /// <summary>A step's staged write, or <c>null</c> when the binding can't stage one.</summary>
  public ISupportsStagedWrite<T>? Write => _write.Value;

  /// <summary>
  /// <c>true</c> when a step's write stages: the binding has the staged
  /// write, and its store accepts it here (an EF Core provider without
  /// transactions declines).
  /// </summary>
  public bool StagesWrites => Write is { CanStage: true };

  /// <summary>A staged location for an engine's bytes, or <c>null</c>.</summary>
  public ISupportsStagedByteLocation<T>? Bytes => _bytes.Value;

  /// <summary>A staged native bulk import, or <c>null</c>.</summary>
  public ISupportsStagedBulkImport<T>? BulkImport => _bulkImport.Value;

  /// <summary>
  /// The binding's in-place publish (<see cref="IInPlacePublishBinding"/>),
  /// or <c>null</c>: a staging item publishes from it, an item into it.
  /// </summary>
  public ISupportsInPlacePublish? InPlacePublish => _inPlacePublish.Value;

  /// <summary>
  /// The binding's native publish (<see cref="INativePublishBinding"/>), or
  /// <c>null</c>: a staging item publishes from it, an item into it.
  /// </summary>
  public ISupportsNativePublish? NativePublish => _nativePublish.Value;

  /// <summary>
  /// The binding's native bulk export (<see cref="IBulkExportBinding"/> on its
  /// medium half), or <c>null</c>: a staging item publishes from it when the
  /// item imports natively from the same provider.
  /// </summary>
  public ISupportsBulkExport? PublishExport => _publishExport.Value;

  /// <summary>
  /// The binding's native bulk import (<see cref="IBulkImportBinding"/> on its
  /// medium half), or <c>null</c>: an item takes a staging item's native
  /// export into it.
  /// </summary>
  public ISupportsBulkImport? PublishImport => _publishImport.Value;
}

/// <summary>Reads <see cref="ItemStaging{T}"/> from a binding.</summary>
internal static class ItemStaging
{
  /// <summary>The staging <paramref name="binding"/>'s halves offer, built over <paramref name="context"/>.</summary>
  public static ItemStaging<T> Of<T>(IBinding<T> binding, BindingContext context)
    where T : notnull => Of(binding, context, stagesWrites: true);

  /// <summary>
  /// What a staging item's <paramref name="binding"/> offers: only its
  /// in-place and native publishes. A staging item already keeps a write out of sight, so
  /// its own writes don't stage (an explicit staging item wins over a
  /// binding's internal staging).
  /// </summary>
  public static ItemStaging<T> OfStagingItem<T>(IBinding<T> binding, BindingContext context)
    where T : notnull => Of(binding, context, stagesWrites: false);

  private static ItemStaging<T> Of<T>(
    IBinding<T> binding,
    BindingContext context,
    bool stagesWrites
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(binding);
    ArgumentNullException.ThrowIfNull(context);
    if (binding is not IBinding<T, object, object> halves)
      return ItemStaging<T>.None;
    var live = new Lazy<BindingContext>(
      () => binding is IComposedBinding composed ? composed.WithLiveMedium(context) : context
    );
    var format = halves.FormatPart;
    var medium = halves.MediumPart;

    Func<ISupportsStagedWrite<T>?>? write =
      stagesWrites && format is IStagedWriteBinding<T> staged && medium is IStagingMedium
        ? () => staged.CreateStagedWrite(live.Value)
        : null;
    var writes = write is null ? null : new Lazy<ISupportsStagedWrite<T>?>(write);
    Func<ISupportsStagedByteLocation<T>?>? bytes =
      writes is not null && medium is IByteAddressableBinding
        ? () => writes.Value as ISupportsStagedByteLocation<T>
        : null;
    Func<ISupportsStagedBulkImport<T>?>? bulkImport =
      stagesWrites && medium is IStagedBulkImportBinding<T> import
        ? () => import.CreateStagedBulkImport(live.Value)
        : null;
    Func<ISupportsInPlacePublish?>? inPlacePublish = medium is IInPlacePublishBinding publish
      ? () => publish.CreateInPlacePublish(context)
      : null;
    Func<ISupportsNativePublish?>? nativePublish = medium is INativePublishBinding native
      ? () => native.CreateNativePublish(context)
      : null;
    Func<ISupportsBulkExport?>? publishExport = medium is IBulkExportBinding export
      ? () => export.CreateBulkExport(context)
      : null;
    Func<ISupportsBulkImport?>? publishImport = medium is IBulkImportBinding importer
      ? () => importer.CreateBulkImport(context)
      : null;
    return
      write is null
      && bulkImport is null
      && inPlacePublish is null
      && nativePublish is null
      && publishExport is null
      && publishImport is null
      ? ItemStaging<T>.None
      : new(
        writes is null ? null : () => writes.Value,
        bytes,
        bulkImport,
        inPlacePublish,
        nativePublish,
        publishExport,
        publishImport
      );
  }
}

/// <summary>
/// An item a step writes, as the single-writer pre-flight sees it: the
/// single-writer store its writes land in, and whether a step's write to it
/// stages.
/// </summary>
internal interface ISingleWriterOutput
{
  /// <summary>
  /// The single-writer store (<see cref="IHasSingleWriterStore"/>) a write
  /// to the item lands in; <c>null</c> when its store admits concurrent
  /// writers, or the item can't be written.
  /// </summary>
  string? SingleWriterStore { get; }

  /// <summary><c>true</c> when a step's write to the item stages.</summary>
  bool StagesStepWrite { get; }
}
