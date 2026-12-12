using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Items for tests, built the one way Flowthru builds items: an anchor
/// (<c>Item.Of&lt;T&gt;(label)…</c>) declared in a catalog. Each call declares
/// its anchor in a fresh one-item catalog, so the item binds, carries its
/// checks and has its capability evidence exactly as a catalog property would.
/// </summary>
public static class TestItems
{
  /// <summary>
  /// The context <see cref="Bind{T}(ItemAnchor{T, SingleEnvironment}, BindingContext?)"/>
  /// uses when given none: no configuration and no services, with
  /// <see cref="LocalRoot.Data"/> bound to <see cref="DataDirectory"/>.
  /// </summary>
  public static BindingContext DefaultContext { get; } =
    new BindingContext().WithRoot(LocalRoot.Data, DataDirectory);

  /// <summary>Where <see cref="LocalRoot.Data"/> is in <see cref="DefaultContext"/>.</summary>
  public static string DataDirectory => Path.Combine(Path.GetTempPath(), "flowthru-test-items");

  /// <summary>
  /// Bind <paramref name="item"/> as a one-item catalog would, against
  /// <paramref name="context"/> (<see cref="DefaultContext"/> when omitted).
  /// An anchor with no <c>.Bind</c> is bound in memory.
  /// </summary>
  public static IItem<T> Bind<T>(
    ItemAnchor<T, SingleEnvironment> item,
    BindingContext? context = null
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return new OneItemCatalog(item.Label)
      .WithBindingContext(context ?? DefaultContext)
      .Declared(item);
  }

  /// <summary>
  /// Bind an anchor that opted into capabilities (<c>.Streamable()</c>,
  /// <c>.ByteAddressable()</c>, …), keeping them, as
  /// <see cref="Bind{T}(ItemAnchor{T, SingleEnvironment}, BindingContext?)"/> does.
  /// </summary>
  public static IItem<T> Bind<T, TFormat, TMedium>(
    ItemAnchor<T, SingleEnvironment, TFormat, TMedium> item,
    BindingContext? context = null
  )
    where T : notnull
    where TFormat : class
    where TMedium : class
  {
    ArgumentNullException.ThrowIfNull(item);
    return new OneItemCatalog(item.Label)
      .WithBindingContext(context ?? DefaultContext)
      .Declared(item);
  }

  /// <summary>An item bound in memory: <c>Item.Of&lt;T&gt;(label).Bind(b =&gt; b.Memory())</c>.</summary>
  public static IItem<T> Memory<T>(string label)
    where T : notnull => Bind(Item.Of<T>(label).Bind(b => b.Memory()));

  /// <summary>
  /// An item over <paramref name="adapter"/>, declared with a binding that
  /// hands the adapter out (<see cref="TestBindings.Adapter{T}"/>): for tests
  /// that need a fake store.
  /// </summary>
  /// <param name="label">The item's label.</param>
  /// <param name="adapter">The live adapter the item reads and writes.</param>
  /// <param name="structuralChecks">
  /// How the adapter's probes become built-in check results;
  /// <see cref="StructuralChecks{T}.Standard"/> when <c>null</c>.
  /// </param>
  /// <param name="traits">
  /// The binding's traits; <see cref="BindingTraits.Memory"/> for a
  /// <see cref="MemoryStorageAdapter{T}"/> and <see cref="BindingTraits.Default"/>
  /// otherwise when <c>null</c>.
  /// </param>
  public static IItem<T> Over<T>(
    string label,
    IStorageAdapter<T> adapter,
    StructuralChecks<T>? structuralChecks = null,
    BindingTraits? traits = null
  )
    where T : notnull =>
    Bind(Item.Of<T>(label).Bind(_ => TestBindings.Adapter(adapter, structuralChecks, traits)));

  /// <summary>
  /// A row item over <paramref name="adapter"/> whose declaration opts into
  /// exactly the capabilities given: <c>.Streamable()</c> for
  /// <paramref name="streaming"/>, <c>.StreamingSink()</c> for
  /// <paramref name="sink"/>, <c>.BulkExportable()</c> for
  /// <paramref name="bulkExport"/> and <c>.BulkImportable()</c> for
  /// <paramref name="bulkImport"/>. A capability left <c>null</c> isn't
  /// declared, so the item doesn't have it, whatever the adapter implements.
  /// </summary>
  /// <param name="label">The item's label.</param>
  /// <param name="adapter">The live adapter the item reads and writes.</param>
  /// <param name="streaming">The streaming read the item declares.</param>
  /// <param name="sink">The streaming write the item declares.</param>
  /// <param name="bulkExport">The native export the item declares.</param>
  /// <param name="bulkImport">The native import the item declares.</param>
  /// <param name="declare">Checks or constraints on the anchor, before the opt-ins.</param>
  public static IItem<IEnumerable<TRow>> Capable<TRow>(
    string label,
    IStorageAdapter<IEnumerable<TRow>> adapter,
    ISupportsStreamingView<TRow>? streaming = null,
    ISupportsStreamingSink<TRow>? sink = null,
    ISupportsBulkExport? bulkExport = null,
    ISupportsBulkImport? bulkImport = null,
    Func<
      ItemAnchor<IEnumerable<TRow>, SingleEnvironment>,
      ItemAnchor<IEnumerable<TRow>, SingleEnvironment>
    >? declare = null
  )
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(adapter);
    var binding = new CapableAdapterBinding<TRow>(adapter, streaming, sink, bulkExport, bulkImport);
    var anchor = (declare ?? (a => a))(Item.Of<IEnumerable<TRow>>(label));
    var optIns = new Queue<string>();
    if (streaming is not null)
      optIns.Enqueue(ItemCapability.Streamable);
    if (sink is not null)
      optIns.Enqueue(ItemCapability.StreamingSink);
    if (bulkExport is not null)
      optIns.Enqueue(ItemCapability.BulkExportable);
    if (bulkImport is not null)
      optIns.Enqueue(ItemCapability.BulkImportable);
    if (optIns.Count == 0)
      return Bind(anchor.Bind(_ => binding));
    return optIns.Dequeue() switch
    {
      ItemCapability.Streamable => OptIn(anchor.Streamable(), optIns, binding),
      ItemCapability.StreamingSink => OptIn(anchor.StreamingSink(), optIns, binding),
      ItemCapability.BulkExportable => OptIn(anchor.BulkExportable(), optIns, binding),
      _ => OptIn(anchor.BulkImportable(), optIns, binding),
    };
  }

  // Each opt-in changes the anchor's type, so the rest are applied by a
  // generic recursion; the store implements every capability, so it converts
  // to whatever binding type the opt-ins ask for.
  private static IItem<IEnumerable<TRow>> OptIn<TRow, TFormat, TMedium>(
    ItemAnchor<IEnumerable<TRow>, SingleEnvironment, TFormat, TMedium> anchor,
    Queue<string> rest,
    CapableAdapterBinding<TRow> binding
  )
    where TRow : notnull
    where TFormat : class
    where TMedium : class
  {
    if (rest.Count == 0)
      return Bind(anchor.Bind(_ => (IBinding<IEnumerable<TRow>, TFormat, TMedium>)(object)binding));
    return rest.Dequeue() switch
    {
      ItemCapability.Streamable => OptIn(anchor.Streamable(), rest, binding),
      ItemCapability.StreamingSink => OptIn(anchor.StreamingSink(), rest, binding),
      ItemCapability.BulkExportable => OptIn(anchor.BulkExportable(), rest, binding),
      _ => OptIn(anchor.BulkImportable(), rest, binding),
    };
  }

  // A one-item catalog, so test items bind through the same path as catalog
  // properties.
  private sealed class OneItemCatalog(string label) : CatalogAbstract($"TestItems({label})")
  {
    public IItem<T> Declared<T>(ItemAnchor<T, SingleEnvironment> item)
      where T : notnull => Declare(item, propertyName: item.Label);

    public IItem<T> Declared<T, TFormat, TMedium>(
      ItemAnchor<T, SingleEnvironment, TFormat, TMedium> item
    )
      where T : notnull
      where TFormat : class
      where TMedium : class => Declare(item, propertyName: item.Label);
  }
}

/// <summary>Binding descriptions for tests.</summary>
public static class TestBindings
{
  /// <summary>
  /// A binding whose adapter is <paramref name="adapter"/>, for a test that
  /// needs a fake store: <c>.Bind(_ =&gt; TestBindings.Adapter(adapter))</c>.
  /// </summary>
  /// <param name="adapter">The live adapter every bind hands out.</param>
  /// <param name="structuralChecks">
  /// How the adapter's probes become built-in check results;
  /// <see cref="StructuralChecks{T}.Standard"/> when <c>null</c>.
  /// </param>
  /// <param name="traits">
  /// The binding's traits; <see cref="BindingTraits.Memory"/> for a
  /// <see cref="MemoryStorageAdapter{T}"/> and <see cref="BindingTraits.Default"/>
  /// otherwise when <c>null</c>.
  /// </param>
  public static IBinding<T> Adapter<T>(
    IStorageAdapter<T> adapter,
    StructuralChecks<T>? structuralChecks = null,
    BindingTraits? traits = null
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(adapter);
    return new AdapterBinding<T>(
      adapter,
      structuralChecks ?? StructuralChecks<T>.Standard,
      traits ?? (adapter is MemoryStorageAdapter<T> ? BindingTraits.Memory : BindingTraits.Default)
    );
  }

  /// <summary>
  /// A store binding over <paramref name="adapter"/>, which streams reads, so
  /// an anchor can opt into <c>.Streamable()</c>:
  /// <c>Item.Of&lt;IEnumerable&lt;int&gt;&gt;("rows").Streamable().Bind(_ =&gt; TestBindings.Streaming(adapter))</c>.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="adapter"/> isn't an <see cref="ISupportsStreamingView{TRow}"/>.
  /// </exception>
  public static StreamingAdapterBinding<TRow> Streaming<TRow>(
    IStorageAdapter<IEnumerable<TRow>> adapter
  )
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(adapter);
    return adapter is ISupportsStreamingView<TRow> view
      ? new StreamingAdapterBinding<TRow>(adapter, view)
      : throw new ArgumentException(
        $"A {adapter.GetType().Name} doesn't stream reads, so it can't back a streamable test item.",
        nameof(adapter)
      );
  }

  /// <summary>
  /// A writable store binding over <paramref name="adapter"/>, which takes its
  /// rows through a streaming sink, so an anchor can opt into
  /// <c>.StreamingSink()</c> and be a bulk transfer's streaming target.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="adapter"/> isn't an <see cref="ISupportsStreamingSink{TRow}"/>.
  /// </exception>
  public static StreamingSinkAdapterBinding<TRow> StreamingSink<TRow>(
    IStorageAdapter<IEnumerable<TRow>> adapter
  )
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(adapter);
    return adapter is ISupportsStreamingSink<TRow> sink
      ? new StreamingSinkAdapterBinding<TRow>(adapter, sink)
      : throw new ArgumentException(
        $"A {adapter.GetType().Name} has no streaming sink, so it can't back a sink test item.",
        nameof(adapter)
      );
  }

  /// <summary>
  /// A store binding over <paramref name="adapter"/> whose bytes are where
  /// <paramref name="location"/> says, encoded as <paramref name="encoding"/>
  /// (opaque when not given), so an anchor can opt into
  /// <c>.ByteAddressable()</c> and hand its in-place view to an engine.
  /// </summary>
  public static ByteAddressableAdapterBinding<T> ByteAddressable<T>(
    IStorageAdapter<T> adapter,
    ISupportsByteLocation location,
    ByteEncoding? encoding = null
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(adapter);
    ArgumentNullException.ThrowIfNull(location);
    return new ByteAddressableAdapterBinding<T>(adapter, location, encoding);
  }

  private sealed record AdapterBinding<T>(
    IStorageAdapter<T> Adapter,
    StructuralChecks<T> StructuralChecks,
    BindingTraits Traits
  ) : IBinding<T>
    where T : notnull
  {
    public string Format => "adapter";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

    public IReadOnlyList<ResourceCheck> ResourceChecks => [];

    public IStorageAdapter<T> CreateAdapter(BindingContext context) => Adapter;
  }
}

/// <summary>
/// A test store whose adapter streams reads (<see cref="TestBindings.Streaming{TRow}"/>).
/// </summary>
/// <typeparam name="TRow">The streamed row type.</typeparam>
public sealed record StreamingAdapterBinding<TRow>
  : StoreBinding<IEnumerable<TRow>, StreamingAdapterBinding<TRow>>,
    IStreamableBinding<TRow>,
    IWritableFormat,
    IWritableMedium
  where TRow : notnull
{
  private readonly IStorageAdapter<IEnumerable<TRow>> _adapter;
  private readonly ISupportsStreamingView<TRow> _view;

  internal StreamingAdapterBinding(
    IStorageAdapter<IEnumerable<TRow>> adapter,
    ISupportsStreamingView<TRow> view
  )
  {
    _adapter = adapter;
    _view = view;
  }

  /// <inheritdoc/>
  protected override StreamingAdapterBinding<TRow> Self => this;

  /// <inheritdoc/>
  public override string Format => "streaming-adapter";

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values { get; } =
    new Dictionary<string, string>();

  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public override StreamingAdapterBinding<TRow> WithValues(
    IReadOnlyDictionary<string, string> values
  ) => this;

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context) =>
    _adapter;

  /// <inheritdoc/>
  public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) => _view;
}

/// <summary>
/// A writable test store whose adapter takes rows through a streaming sink
/// (<see cref="TestBindings.StreamingSink{TRow}"/>).
/// </summary>
/// <typeparam name="TRow">The written row type.</typeparam>
public sealed record StreamingSinkAdapterBinding<TRow>
  : StoreBinding<IEnumerable<TRow>, StreamingSinkAdapterBinding<TRow>>,
    IStreamingSinkBinding<TRow>,
    IWritableMedium
  where TRow : notnull
{
  private readonly IStorageAdapter<IEnumerable<TRow>> _adapter;
  private readonly ISupportsStreamingSink<TRow> _sink;

  internal StreamingSinkAdapterBinding(
    IStorageAdapter<IEnumerable<TRow>> adapter,
    ISupportsStreamingSink<TRow> sink
  )
  {
    _adapter = adapter;
    _sink = sink;
  }

  /// <inheritdoc/>
  protected override StreamingSinkAdapterBinding<TRow> Self => this;

  /// <inheritdoc/>
  public override string Format => "streaming-sink-adapter";

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values { get; } =
    new Dictionary<string, string>();

  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public override StreamingSinkAdapterBinding<TRow> WithValues(
    IReadOnlyDictionary<string, string> values
  ) => this;

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context) =>
    _adapter;

  /// <inheritdoc/>
  public ISupportsStreamingSink<TRow> CreateStreamingSink(BindingContext context) => _sink;
}

/// <summary>
/// A test store whose bytes have a location
/// (<see cref="TestBindings.ByteAddressable{T}"/>).
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed record ByteAddressableAdapterBinding<T>
  : StoreBinding<T, ByteAddressableAdapterBinding<T>>,
    IByteAddressableBinding,
    IWritableFormat,
    IWritableMedium
  where T : notnull
{
  private readonly IStorageAdapter<T> _adapter;
  private readonly ISupportsByteLocation _location;
  private readonly ByteEncoding? _encoding;

  internal ByteAddressableAdapterBinding(
    IStorageAdapter<T> adapter,
    ISupportsByteLocation location,
    ByteEncoding? encoding
  )
  {
    _adapter = adapter;
    _location = location;
    _encoding = encoding;
  }

  /// <inheritdoc/>
  protected override ByteAddressableAdapterBinding<T> Self => this;

  /// <inheritdoc/>
  public override string Format => "byte-addressable-adapter";

  /// <inheritdoc/>
  public override ByteEncoding ByteEncoding => _encoding ?? base.ByteEncoding;

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values { get; } =
    new Dictionary<string, string>();

  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public override ByteAddressableAdapterBinding<T> WithValues(
    IReadOnlyDictionary<string, string> values
  ) => this;

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapter(BindingContext context) => _adapter;

  /// <inheritdoc/>
  public ISupportsByteLocation CreateByteLocation(BindingContext context) => _location;
}

/// <summary>
/// A test store that can carry every streaming and bulk capability
/// (<see cref="TestItems.Capable{TRow}"/>): it builds the views it was given,
/// and refuses one it wasn't, so a declaration that opts into a capability
/// the test didn't supply fails as a binding failure.
/// </summary>
/// <typeparam name="TRow">The item's row type.</typeparam>
public sealed record CapableAdapterBinding<TRow>
  : StoreBinding<IEnumerable<TRow>, CapableAdapterBinding<TRow>>,
    IStreamableBinding<TRow>,
    IStreamingSinkBinding<TRow>,
    IWritableMedium,
    IBulkExportBinding,
    IBulkImportBinding
  where TRow : notnull
{
  private readonly IStorageAdapter<IEnumerable<TRow>> _adapter;
  private readonly ISupportsStreamingView<TRow>? _streaming;
  private readonly ISupportsStreamingSink<TRow>? _sink;
  private readonly ISupportsBulkExport? _bulkExport;
  private readonly ISupportsBulkImport? _bulkImport;

  internal CapableAdapterBinding(
    IStorageAdapter<IEnumerable<TRow>> adapter,
    ISupportsStreamingView<TRow>? streaming,
    ISupportsStreamingSink<TRow>? sink,
    ISupportsBulkExport? bulkExport,
    ISupportsBulkImport? bulkImport
  )
  {
    _adapter = adapter;
    _streaming = streaming;
    _sink = sink;
    _bulkExport = bulkExport;
    _bulkImport = bulkImport;
  }

  /// <inheritdoc/>
  protected override CapableAdapterBinding<TRow> Self => this;

  /// <inheritdoc/>
  public override string Format => "capable-adapter";

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values { get; } =
    new Dictionary<string, string>();

  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public override CapableAdapterBinding<TRow> WithValues(
    IReadOnlyDictionary<string, string> values
  ) => this;

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context) =>
    _adapter;

  /// <inheritdoc/>
  public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) =>
    _streaming ?? throw Missing(ItemCapability.Streamable);

  /// <inheritdoc/>
  public ISupportsStreamingSink<TRow> CreateStreamingSink(BindingContext context) =>
    _sink ?? throw Missing(ItemCapability.StreamingSink);

  /// <inheritdoc/>
  public ISupportsBulkExport CreateBulkExport(BindingContext context) =>
    _bulkExport ?? throw Missing(ItemCapability.BulkExportable);

  /// <inheritdoc/>
  public ISupportsBulkImport CreateBulkImport(BindingContext context) =>
    _bulkImport ?? throw Missing(ItemCapability.BulkImportable);

  private static InvalidOperationException Missing(string capability) =>
    new($"The test store was given no {capability} view.");
}
