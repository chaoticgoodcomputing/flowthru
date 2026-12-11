using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The in-place view of a catalog item, from <c>item.InPlace()</c>: a handle
/// an engine uses to read or write the item's stored data where it lives (a
/// native <c>COPY</c>, an embedded engine reading a Parquet file). It can't be
/// enumerated and never loads rows into .NET.
/// </summary>
/// <remarks>
/// <para>
/// Each operation demands exactly the capability it needs: a bulk transfer's
/// source needs <c>.BulkExportable()</c>, its target <c>.BulkImportable()</c>,
/// and <see cref="LocateBytes"/> and <see cref="WriteBytes"/> need
/// <c>.ByteAddressable()</c>. A missing one throws when the flow is wired.
/// </para>
/// <para>
/// The view is a node of the flow graph standing for its item: label,
/// existence, fingerprint, built-in checks and service dependencies are the
/// item's. Its checks are the item's, honored in place: <c>BeforeRead</c> by
/// a separate read before the engine reads, write checks on a stage when the
/// binding can stage the engine's write, <c>AfterWrite</c> by a separate read
/// when it can't.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's value type, what the stored data would load as.</typeparam>
public sealed class InPlaceView<T>
  : IItem,
    IHasBuiltinChecks,
    IHasBindingTraits,
    IConstrainedItem,
    IStagesWrites
  where T : notnull
{
  private readonly ISupportsByteLocation? _bytes;
  private readonly ISupportsBulkExport? _bulkExport;
  private readonly ISupportsBulkImport? _bulkImport;
  private readonly ItemStaging<T> _staging;

  private InPlaceView(
    IItem<T> item,
    IReadOnlyList<string> capabilities,
    ISupportsByteLocation? bytes,
    ISupportsBulkExport? bulkExport,
    ISupportsBulkImport? bulkImport,
    ItemStaging<T> staging
  )
  {
    Item = item;
    Capabilities = capabilities;
    _bytes = bytes;
    _bulkExport = bulkExport;
    _bulkImport = bulkImport;
    _staging = staging;
  }

  /// <summary>The item this view stands for.</summary>
  public IItem<T> Item { get; }

  /// <summary>
  /// The in-place capabilities this view has (<see cref="ItemCapability.ByteAddressable"/>,
  /// <see cref="ItemCapability.BulkExportable"/>, <see cref="ItemCapability.BulkImportable"/>).
  /// </summary>
  public IReadOnlyList<string> Capabilities { get; }

  /// <inheritdoc/>
  public string Label => Item.Label;

  /// <summary>
  /// Where the item's bytes live, for an engine that reads them natively.
  /// Demands <c>.ByteAddressable()</c>. The effect resolves the location (and,
  /// for a remote one, mints its access handoff) when it runs. The engine
  /// runs <see cref="CheckBeforeRead"/> first, so the item's
  /// <c>BeforeRead</c> checks judge what it is about to read.
  /// </summary>
  /// <exception cref="InvalidOperationException">The view isn't byte-addressable.</exception>
  public FlowIO<ByteLocation> LocateBytes() =>
    Require(_bytes, ItemCapability.ByteAddressable).LocateBytes();

  /// <summary>
  /// The separate read that honors the item's <c>BeforeRead</c> checks before
  /// an engine reads it in place: refused when the item is marked invalid, and
  /// failed with <see cref="RuntimeError.CheckFailed"/> when an Error check
  /// fails. A no-op when no check runs then.
  /// </summary>
  public FlowIO<FlowUnit> CheckBeforeRead() => InPlaceChecks.BeforeRead(Item);

  /// <summary>
  /// Have an engine write the item's bytes in place, honoring its write
  /// checks. Demands <c>.ByteAddressable()</c>. When a check runs at write and
  /// the binding stages (its format stages writes, on a medium that stages to a
  /// byte-addressable location), <paramref name="write"/> gets the stage's
  /// location, the checks judge what it wrote, and the stage is published or
  /// discarded. Otherwise it gets the item's own location, and the
  /// <c>AfterWrite</c> checks judge what was stored afterwards.
  /// </summary>
  /// <param name="write">The engine's write to the location it is given.</param>
  /// <exception cref="InvalidOperationException">The view isn't byte-addressable.</exception>
  public FlowIO<FlowUnit> WriteBytes(Func<ByteLocation, FlowIO<FlowUnit>> write)
  {
    ArgumentNullException.ThrowIfNull(write);
    var bytes = Require(_bytes, ItemCapability.ByteAddressable);
    return InPlaceChecks.Write(
      Item,
      bytes.LocateBytes().Bind(write),
      _staging.Bytes is { } staging ? () => StageBytes(staging, write) : null,
      $"InPlaceView[{Label}].WriteBytes"
    );
  }

  private static FlowIO<IStagedWrite<T>> StageBytes(
    ISupportsStagedByteLocation<T> staging,
    Func<ByteLocation, FlowIO<FlowUnit>> write
  ) =>
    staging
      .StageBytes()
      .Bind(stage =>
        stage
          .LocateBytes()
          .Bind(write)
          .Map(_ => (IStagedWrite<T>)stage)
          .Catch(failed => stage.Discard().Bind(_ => FlowIO.Fail<IStagedWrite<T>>(failed)))
      );

  /// <summary>The native bulk export; demands <c>.BulkExportable()</c>.</summary>
  internal ISupportsBulkExport BulkExport => Require(_bulkExport, ItemCapability.BulkExportable);

  /// <summary>The native bulk import; demands <c>.BulkImportable()</c>.</summary>
  internal ISupportsBulkImport BulkImport => Require(_bulkImport, ItemCapability.BulkImportable);

  /// <summary>The native bulk import that stages, or <c>null</c> when the binding can't stage one.</summary>
  internal ISupportsStagedBulkImport<T>? StagedBulkImport => _staging.BulkImport;

  /// <summary><c>true</c> when the view has <paramref name="capability"/>.</summary>
  internal bool Has(string capability) => Capabilities.Contains(capability);

  private TCapability Require<TCapability>(TCapability? capability, string name)
    where TCapability : class =>
    capability
    ?? throw new InvalidOperationException(
      $"Item '{Label}' isn't declared .{name}(), so its in-place view can't do this. "
        + $"Add .{name}() to its declaration, before .Bind(…)."
    );

  /// <summary>
  /// The in-place view of <paramref name="item"/>. A declared item has the
  /// capabilities its declaration opted into; an item built directly from an
  /// adapter has the ones its adapter implements.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item has no in-place capability.</exception>
  internal static InPlaceView<T> Of(IItem<T> item)
  {
    ArgumentNullException.ThrowIfNull(item);
    ISupportsByteLocation? bytes;
    ISupportsBulkExport? export;
    ISupportsBulkImport? import;
    var staging = ItemStaging<T>.None;
    switch (item)
    {
      case Item<T> { Capabilities: { } declared } typed:
        bytes = declared.Get<ISupportsByteLocation>(ItemCapability.ByteAddressable);
        export = declared.Get<ISupportsBulkExport>(ItemCapability.BulkExportable);
        import = declared.Get<ISupportsBulkImport>(ItemCapability.BulkImportable);
        staging = typed.Staging;
        if (bytes is null && export is null && import is null)
          throw new InvalidOperationException(
            $"Item '{item.Label}' isn't declared with an in-place capability, so it has no "
              + ".InPlace() view. Add .ByteAddressable(), .BulkExportable() or .BulkImportable() "
              + "to its declaration, before .Bind(…)."
          );
        break;
      case Item<T> direct:
        bytes =
          (direct.Storage as IHasStorageMedium)?.Medium as ISupportsByteLocation
          ?? direct.Storage as ISupportsByteLocation;
        export = direct.Storage as ISupportsBulkExport;
        import = direct.Storage as ISupportsBulkImport;
        staging = direct.Staging;
        break;
      default:
        bytes = item as ISupportsByteLocation;
        export = item.TryGetBulkExport();
        import = item.TryGetBulkImport();
        break;
    }
    if (bytes is null && export is null && import is null)
      throw new InvalidOperationException(
        $"Item '{item.Label}' is a {Describe(item)}, which can't be read or written in place."
      );
    var capabilities = new List<string>();
    if (bytes is not null)
      capabilities.Add(ItemCapability.ByteAddressable);
    if (export is not null)
      capabilities.Add(ItemCapability.BulkExportable);
    if (import is not null)
      capabilities.Add(ItemCapability.BulkImportable);
    return new(item, capabilities, bytes, export, import, staging);
  }

  private static string Describe(IItem<T> item) =>
    item is Item<T> direct ? $"{direct.Storage.GetType().Name} item" : item.GetType().Name;

  // ── IItem: the view stands for its item ────────────────────────────────

  // The engine touches the item's stored data in place.
  ItemChecking IItem.Checking => new(Item.Checking.Declared, new AccessPath.InPlace());

  /// <inheritdoc/>
  public NodeTraits Traits => Item.Traits;

  /// <inheritdoc/>
  public Type DataType => typeof(InPlaceView<T>);

  /// <inheritdoc/>
  public bool HasEfficientCount => Item.HasEfficientCount;

  /// <inheritdoc/>
  public string? StorageKind => Item.StorageKind;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => Item.ServiceDependencies;

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => Item.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> Validate() => Item.Validate();

  /// <inheritdoc/>
  public FlowIO<string>? TryGetFingerprint() => Item.TryGetFingerprint();

  /// <inheritdoc/>
  public ISupportsStagedLeftoverCleanup? TryGetStagedLeftoverCleanup() =>
    Item.TryGetStagedLeftoverCleanup();

  /// <inheritdoc/>
  public BuiltinCheckSet Builtins => BuiltinCheckRuns.DeclaredBy(Item);

  /// <inheritdoc/>
  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
    BuiltinCheckRuns.Of(Item, probe, sampleSize);

  /// <summary>Refused: an in-place view never loads its data into .NET.</summary>
  public FlowIO<object> LoadUntyped() => Refuse<object>("LoadUntyped", "load");

  /// <summary>Refused: an in-place view never takes data from .NET.</summary>
  public FlowIO<FlowUnit> SaveUntyped(object data) => Refuse<FlowUnit>("SaveUntyped", "save");

  private FlowIO<A> Refuse<A>(string operation, string verb) =>
    FlowIO.Fail<A>(
      new RuntimeError.External(
        $"InPlaceView[{Label}].{operation}",
        new InvalidOperationException(
          $"The in-place view of '{Label}' can't {verb} data through .NET: an engine reads and "
            + "writes it where it lives. Use the item itself to load or save it."
        )
      )
    );

  BindingTraits IHasBindingTraits.BindingTraits =>
    Item is IHasBindingTraits traits ? traits.BindingTraits : BindingTraits.Default;

  ItemConstraints IConstrainedItem.Constraints =>
    Item is IConstrainedItem constrained ? constrained.Constraints : ItemConstraints.Empty;

  StorageTraits IConstrainedItem.AdapterTraits =>
    Item is IConstrainedItem constrained ? constrained.AdapterTraits : new StorageTraits();

  // An engine's in-place write stages when the binding can stage it: a stage
  // for its bytes, or a staged bulk import.
  bool IStagesWrites.StagesWrites =>
    (Has(ItemCapability.ByteAddressable) && _staging.Bytes is not null)
    || (Has(ItemCapability.BulkImportable) && _staging.BulkImport is not null);
}
