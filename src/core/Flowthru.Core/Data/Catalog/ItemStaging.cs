using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The staging a declared item's binding offers, whether or not the item
/// opts into <c>.Staged()</c>: read from the capability interfaces on the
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
/// <c>.Staged()</c> makes the compiler check the first of these in every
/// environment; without it, the selected environment's binding decides.
/// Each capability is built on first use, over the binding's live medium.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
internal sealed class ItemStaging<T>
{
  private readonly Lazy<ISupportsStagedWrite<T>?> _write;
  private readonly Lazy<ISupportsStagedByteLocation<T>?> _bytes;
  private readonly Lazy<ISupportsStagedBulkImport<T>?> _bulkImport;

  /// <summary>No staging: an item built from an adapter, or a binding without halves.</summary>
  public static ItemStaging<T> None { get; } = new(null, null, null);

  internal ItemStaging(
    Func<ISupportsStagedWrite<T>?>? write,
    Func<ISupportsStagedByteLocation<T>?>? bytes,
    Func<ISupportsStagedBulkImport<T>?>? bulkImport
  )
  {
    _write = new(write ?? (() => null));
    _bytes = new(bytes ?? (() => null));
    _bulkImport = new(bulkImport ?? (() => null));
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
}

/// <summary>Reads <see cref="ItemStaging{T}"/> from a binding.</summary>
internal static class ItemStaging
{
  /// <summary>The staging <paramref name="binding"/>'s halves offer, built over <paramref name="context"/>.</summary>
  public static ItemStaging<T> Of<T>(IBinding<T> binding, BindingContext context)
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
      format is IStagedWriteBinding<T> staged && medium is IStagingMedium
        ? () => staged.CreateStagedWrite(live.Value)
        : null;
    var writes = write is null ? null : new Lazy<ISupportsStagedWrite<T>?>(write);
    Func<ISupportsStagedByteLocation<T>?>? bytes =
      writes is not null && medium is IByteAddressableBinding
        ? () => writes.Value as ISupportsStagedByteLocation<T>
        : null;
    Func<ISupportsStagedBulkImport<T>?>? bulkImport = medium is IStagedBulkImportBinding<T> import
      ? () => import.CreateStagedBulkImport(live.Value)
      : null;
    return write is null && bulkImport is null
      ? ItemStaging<T>.None
      : new(writes is null ? null : () => writes.Value, bytes, bulkImport);
  }
}
