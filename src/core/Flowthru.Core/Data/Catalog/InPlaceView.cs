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
/// and <see cref="LocateBytes"/>, <see cref="WriteBytes"/> and
/// <see cref="ByteEncoding"/> need <c>.ByteAddressable()</c>. A missing one
/// throws when the flow is wired.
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
    IStagesWrites,
    ISingleWriterOutput
  where T : notnull
{
  private readonly AddressedBytes? _bytes;
  private readonly ISupportsBulkExport? _bulkExport;
  private readonly ISupportsBulkImport? _bulkImport;
  private readonly ItemStaging<T> _staging;

  private InPlaceView(
    IItem<T> item,
    IReadOnlyList<string> capabilities,
    AddressedBytes? bytes,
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
    Require(_bytes, ItemCapability.ByteAddressable).Locator.LocateBytes();

  /// <summary>
  /// How the item's bytes are encoded, as its binding's format half declares
  /// it: Parquet, CSV, JSON, or opaque. Demands <c>.ByteAddressable()</c>.
  /// Known as soon as the item binds, with no I/O, so an engine that reads
  /// only some encodings refuses the item before it runs. A staged write is
  /// encoded the same way.
  /// </summary>
  /// <exception cref="InvalidOperationException">The view isn't byte-addressable.</exception>
  public ByteEncoding ByteEncoding => Require(_bytes, ItemCapability.ByteAddressable).Encoding;

  /// <summary>
  /// The separate read that honors the item's <c>BeforeRead</c> checks before
  /// an engine reads it in place: refused when the item is marked invalid, and
  /// failed with <see cref="RuntimeError.CheckFailed"/> when an Error check
  /// fails. A no-op when no check runs then.
  /// </summary>
  /// <param name="run">The step's run, as its scheduler passed it: its marks and check cache.</param>
  public FlowIO<FlowUnit> CheckBeforeRead(Flow.StepRun run)
  {
    ArgumentNullException.ThrowIfNull(run);
    return InPlaceChecks.BeforeRead(run.Run, Item);
  }

  /// <summary>
  /// Have an engine write the item's bytes in place, honoring its write
  /// checks. Demands <c>.ByteAddressable()</c>. When a check runs at write and
  /// the binding stages (its format stages writes, on a medium that stages to a
  /// byte-addressable location), <paramref name="write"/> gets the stage's
  /// location, the checks judge what it wrote, and the stage is published or
  /// discarded. Otherwise it gets the item's own location, and the
  /// <c>AfterWrite</c> checks judge what was stored afterwards.
  /// </summary>
  /// <param name="run">The step's run, as its scheduler passed it: the checks record into it.</param>
  /// <param name="write">The engine's write to the location it is given.</param>
  /// <exception cref="InvalidOperationException">The view isn't byte-addressable.</exception>
  public FlowIO<FlowUnit> WriteBytes(Flow.StepRun run, Func<ByteLocation, FlowIO<FlowUnit>> write)
  {
    ArgumentNullException.ThrowIfNull(run);
    ArgumentNullException.ThrowIfNull(write);
    var bytes = Require(_bytes, ItemCapability.ByteAddressable);
    return InPlaceChecks.Write(
      run.Run,
      Item,
      bytes.Locator.LocateBytes().Bind(write),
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
  /// The in-place view of <paramref name="item"/>, with the capabilities its
  /// declaration opted into. Only a catalog's own items have one: an item of
  /// another kind has no declaration, whatever interfaces it implements.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item has no in-place capability.</exception>
  internal static InPlaceView<T> Of(IItem<T> item)
  {
    ArgumentNullException.ThrowIfNull(item);
    if (item is not Item<T> typed)
      throw new InvalidOperationException(
        $"Item '{item.Label}' is a {item.GetType().Name}, not an item a catalog declared, so it "
          + "has no .InPlace() view. Declare it in a catalog with .ByteAddressable(), "
          + ".BulkExportable() or .BulkImportable() before .Bind(…)."
      );
    var declared = typed.Capabilities;
    var bytes = declared.Get<AddressedBytes>(ItemCapability.ByteAddressable);
    var export = declared.Get<ISupportsBulkExport>(ItemCapability.BulkExportable);
    var import = declared.Get<ISupportsBulkImport>(ItemCapability.BulkImportable);
    if (bytes is null && export is null && import is null)
      throw new InvalidOperationException(
        $"Item '{item.Label}' isn't declared with an in-place capability, so it has no "
          + ".InPlace() view. Add .ByteAddressable(), .BulkExportable() or .BulkImportable() "
          + "to its declaration, before .Bind(…)."
      );
    var capabilities = new List<string>();
    if (bytes is not null)
      capabilities.Add(ItemCapability.ByteAddressable);
    if (export is not null)
      capabilities.Add(ItemCapability.BulkExportable);
    if (import is not null)
      capabilities.Add(ItemCapability.BulkImportable);
    return new(item, capabilities, bytes, export, import, typed.Staging);
  }

  // ── IItem: the view stands for its item ────────────────────────────────

  // The engine touches the item's stored data in place.
  ItemChecking IItem.Checking => new(Item.Checking.Declared, new AccessPath.InPlace());

  /// <inheritdoc/>
  public NodeTraits Traits => Item.Traits;

  /// <inheritdoc/>
  public Type DataType => typeof(InPlaceView<T>);

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => Item.ServiceDependencies;

  // The item's storage, which the engine touches in place.
  StorageFacets IItem.StorageFacets => Item.StorageFacets;

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => Item.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> Validate() => Item.Validate();

  /// <inheritdoc/>
  public BuiltinCheckSet Builtins => BuiltinCheckRuns.DeclaredBy(Item);

  /// <inheritdoc/>
  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
    BuiltinCheckRuns.Of(Item, probe, sampleSize);

  BindingTraits IHasBindingTraits.BindingTraits =>
    Item is IHasBindingTraits traits ? traits.BindingTraits : BindingTraits.Default;

  ItemConstraints IConstrainedItem.Constraints =>
    Item is IConstrainedItem constrained ? constrained.Constraints : ItemConstraints.Empty;

  // An engine's in-place write stages when the binding can stage it: a stage
  // for its bytes, or a staged bulk import.
  bool IStagesWrites.StagesWrites =>
    (Has(ItemCapability.ByteAddressable) && _staging.Bytes is not null)
    || (Has(ItemCapability.BulkImportable) && _staging.BulkImport is not null);

  // An engine's in-place write lands in the item's store, so the
  // single-writer pre-flight judges it as a write to the item.
  string? ISingleWriterOutput.SingleWriterStore =>
    ((ISingleWriterOutput)(Item<T>)Item).SingleWriterStore;

  bool ISingleWriterOutput.StagesStepWrite =>
    ((Item<T>)Item).StagesViewWrite(((IStagesWrites)this).StagesWrites);
}
