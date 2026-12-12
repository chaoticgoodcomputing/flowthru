using System.Collections.Immutable;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// An item declaration that opted into capabilities (<c>.Streamable()</c>,
/// <c>.Staged()</c>, …). Its <see cref="Bind(Func{BindingBuilder{T}, IBinding{T, TFormat, TMedium}})"/>
/// accepts only bindings whose format half converts to
/// <typeparamref name="TFormat"/> and whose medium half converts to
/// <typeparamref name="TMedium"/>, so the compiler checks every arm.
/// </summary>
/// <remarks>
/// Catalog Developers never name this type: they chain opt-ins, checks and
/// <c>Bind</c> in any order (opt-ins before <c>Bind</c>) and declare the
/// property as <c>IItem&lt;T&gt;</c>. Each opt-in wraps the requirement on
/// the half (or halves) its capability depends on in an
/// <see cref="IAnd{A, B}"/>; <c>object</c> requires nothing.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TEnv">The catalog's environment type.</typeparam>
/// <typeparam name="TFormat">What the format half must be.</typeparam>
/// <typeparam name="TMedium">What the medium half must be.</typeparam>
public sealed class ItemAnchor<T, TEnv, TFormat, TMedium>
  : ItemAnchorBase<T, TEnv, ItemAnchor<T, TEnv, TFormat, TMedium>>
  where T : notnull
  where TFormat : class
  where TMedium : class
{
  private readonly IBinding<T, TFormat, TMedium>? _bind;
  private readonly Func<TEnv, BindingBuilder<T>, IBinding<T, TFormat, TMedium>>? _environmentBind;
  private readonly ImmutableList<Projection> _projections;

  /// <summary>Capability evidence one opt-in projects from a binding's halves.</summary>
  internal sealed record Projection(
    string Capability,
    Func<TFormat, TMedium, CapabilityEvidence> Project
  );

  internal ItemAnchor(
    string label,
    IBinding<T, TFormat, TMedium>? bind,
    Func<TEnv, BindingBuilder<T>, IBinding<T, TFormat, TMedium>>? environmentBind,
    ItemChecks<T> checks,
    ItemConstraints constraints,
    ItemObservations<T> observations,
    BuiltinCheckSet builtins,
    ImmutableList<Projection> projections,
    DeclaredTraits<T> traits
  )
    : base(
      label,
      bind,
      environmentBind is null ? null : (env, b) => environmentBind(env, b),
      checks,
      constraints,
      observations,
      builtins,
      traits
    )
  {
    _bind = bind;
    _environmentBind = environmentBind;
    _projections = projections;
  }

  private protected override ItemAnchor<T, TEnv, TFormat, TMedium> With(
    ItemChecks<T> checks,
    ItemConstraints constraints,
    ItemObservations<T> observations,
    BuiltinCheckSet builtins
  ) =>
    new(
      Label,
      _bind,
      _environmentBind,
      checks,
      constraints,
      observations,
      builtins,
      _projections,
      Traits
    );

  private protected override ItemAnchor<T, TEnv, TFormat, TMedium> WithTraits(
    DeclaredTraits<T> traits
  ) =>
    new(
      Label,
      _bind,
      _environmentBind,
      Checks,
      Constraints,
      Observations,
      Builtins,
      _projections,
      traits
    );

  /// <inheritdoc/>
  public override IReadOnlyList<string> Capabilities =>
    [.. _projections.Select(p => p.Capability), .. base.Capabilities];

  /// <summary>
  /// Bind the item in every environment, to a binding with every capability
  /// the anchor opted into.
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, TMedium> Bind(
    Func<BindingBuilder<T>, IBinding<T, TFormat, TMedium>> bind
  )
  {
    ArgumentNullException.ThrowIfNull(bind);
    RequireUnbound();
    var binding =
      bind(BindingBuilder<T>.Instance)
      ?? throw new InvalidOperationException(
        $"Item '{Label}': the Bind delegate returned null; return a binding description."
      );
    return new(
      Label,
      binding,
      null,
      Checks,
      Constraints,
      Observations,
      Builtins,
      _projections,
      Traits
    );
  }

  /// <summary>The per-environment bind; only the environment extension calls it.</summary>
  internal ItemAnchor<T, TEnv, TFormat, TMedium> BindPerEnvironment(
    Func<TEnv, BindingBuilder<T>, IBinding<T, TFormat, TMedium>> bind
  )
  {
    RequireUnbound();
    return new(
      Label,
      null,
      bind,
      Checks,
      Constraints,
      Observations,
      Builtins,
      _projections,
      Traits
    );
  }

  /// <summary>
  /// Add one capability: wrap each half's requirement, and lift the earlier
  /// opt-ins' projections through the wrapper's <see cref="IAnd{A, B}.Right"/>.
  /// </summary>
  internal ItemAnchor<T, TEnv, TFormat2, TMedium2> With<TFormat2, TMedium2>(
    string capability,
    Func<TFormat2, TFormat> formatRest,
    Func<TMedium2, TMedium> mediumRest,
    Func<TFormat2, TMedium2, CapabilityEvidence> project,
    DeclaredTraits<T>? traits = null
  )
    where TFormat2 : class
    where TMedium2 : class
  {
    if (_bind is not null || _environmentBind is not null)
      throw new InvalidOperationException(
        $"Item '{Label}': declare .{capability}() before .Bind(…), so every binding is "
          + "checked for the capability."
      );
    if (_projections.Any(p => p.Capability == capability))
      throw new InvalidOperationException(
        $"Item '{Label}': .{capability}() is declared twice; declare it once."
      );
    var lifted = _projections
      .Select(p => new ItemAnchor<T, TEnv, TFormat2, TMedium2>.Projection(
        p.Capability,
        (f, m) => p.Project(formatRest(f), mediumRest(m))
      ))
      .ToImmutableList()
      .Add(new ItemAnchor<T, TEnv, TFormat2, TMedium2>.Projection(capability, project));
    return new(
      Label,
      null,
      null,
      Checks,
      Constraints,
      Observations,
      Builtins,
      lifted,
      traits ?? Traits
    );
  }

  /// <summary>
  /// Give the item a staging item: a step that writes the item writes its
  /// staging item instead, the item's checks audit what landed there, and
  /// Core publishes it to the item only when they pass. Every binding must
  /// derive the staging item's binding itself (its medium half is an
  /// <see cref="IStageableBinding"/>); to stage somewhere of your
  /// choosing, give the staging binding with <c>.Staged(b =&gt; …)</c>. Read
  /// it in a flow with <c>catalog.Orders.Staging()</c>.
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, IAnd<IStageableBinding, TMedium>> Staged()
  {
    RequireUnstaged();
    return With<TFormat, IAnd<IStageableBinding, TMedium>>(
      ItemCapability.Staged,
      f => f,
      m => m.Right,
      (_, m) => new CapabilityEvidence.Staged(m.Left),
      Traits with
      {
        Staging = new StagingDeclaration<T>.Derived(),
      }
    );
  }

  /// <summary>
  /// Require that the item's data outlives the run in every environment:
  /// every binding's medium half must persist (<see cref="IPersistentMedium"/>).
  /// An in-memory arm (<c>b.Memory()</c>) is a compile error on that arm.
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, IAnd<IPersistentMedium, TMedium>> Persistent() =>
    With<TFormat, IAnd<IPersistentMedium, TMedium>>(
      ItemCapability.Persistent,
      f => f,
      m => m.Right,
      (_, m) => new CapabilityEvidence.Persistent(m.Left)
    );

  /// <summary>
  /// Make the item transient: data that only matters during a run. Core
  /// clears it after a run that succeeds, and keeps it when the run fails, so
  /// it can be inspected. Every binding's medium half must be able to delete
  /// what it stores (<see cref="IDeletableBinding"/>), so an arm that can't
  /// is a compile error on that arm.
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, IAnd<IDeletableBinding, TMedium>> Transient() =>
    With<TFormat, IAnd<IDeletableBinding, TMedium>>(
      ItemCapability.Transient,
      f => f,
      m => m.Right,
      (_, m) => new CapabilityEvidence.Transient(m.Left),
      Traits with
      {
        Transient = true,
      }
    );

  /// <summary>
  /// Opt into byte addressing: every binding's medium half must say where its
  /// bytes live (<see cref="IByteAddressableBinding"/>). Its format half says
  /// how they are encoded (<see cref="ByteEncoding"/>), which the in-place
  /// view carries for an engine to check.
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, IAnd<IByteAddressableBinding, TMedium>> ByteAddressable() =>
    With<TFormat, IAnd<IByteAddressableBinding, TMedium>>(
      ItemCapability.ByteAddressable,
      f => f,
      m => m.Right,
      (f, m) => new CapabilityEvidence.ByteAddressable(m.Left, CapabilityEvidence.EncodingOf(f))
    );

  /// <summary>
  /// Opt into native bulk export, so the item's in-place view can be a bulk
  /// transfer's source: every binding's medium half must export natively
  /// (<see cref="IBulkExportBinding"/>).
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, IAnd<IBulkExportBinding, TMedium>> BulkExportable() =>
    With<TFormat, IAnd<IBulkExportBinding, TMedium>>(
      ItemCapability.BulkExportable,
      f => f,
      m => m.Right,
      (_, m) => new CapabilityEvidence.BulkExportable(m.Left)
    );

  /// <summary>
  /// Opt into native bulk import, so the item's in-place view can be a bulk
  /// transfer's target: every binding's medium half must import natively
  /// (<see cref="IBulkImportBinding"/>).
  /// </summary>
  public ItemAnchor<T, TEnv, TFormat, IAnd<IBulkImportBinding, TMedium>> BulkImportable() =>
    With<TFormat, IAnd<IBulkImportBinding, TMedium>>(
      ItemCapability.BulkImportable,
      f => f,
      m => m.Right,
      (_, m) => new CapabilityEvidence.BulkImportable(m.Left)
    );

  /// <inheritdoc/>
  internal override (IBinding<T> Resolved, IReadOnlyList<CapabilityEvidence> Evidence) Resolve(
    BindingContext context,
    IBinding<T> declared
  )
  {
    if (declared is not IBinding<T, TFormat, TMedium> typed)
      throw new InvalidOperationException(
        $"Item '{Label}': its {declared.Format} binding lacks a capability the item opts "
          + $"into ({string.Join(", ", Capabilities)})."
      );
    var resolved = typed.WithValues(context.ResolvedValues(Label, typed));
    return (
      resolved,
      _projections.Select(p => p.Project(resolved.FormatPart, resolved.MediumPart)).ToList()
    );
  }

  /// <inheritdoc/>
  internal override IReadOnlyList<CapabilityEvidence> StagingEvidence(IBinding<T> staging) =>
    staging is IBinding<T, TFormat, TMedium> typed
      ? _projections
        .Where(p => p.Capability != ItemCapability.Staged)
        .Select(p => p.Project(typed.FormatPart, typed.MediumPart))
        .ToList()
      : [];
}

/// <summary>
/// The capability opt-ins on an anchor that hasn't opted into any yet, and
/// the row-typed opt-ins (whose row type is inferred from the anchor).
/// </summary>
public static class ItemAnchorCapabilityExtensions
{
  /// <summary>
  /// Opt into streaming reads, so the item has the <c>.AsStream()</c> view:
  /// every binding's format half must stream (<see cref="IStreamableBinding{TRow}"/>).
  /// </summary>
  public static ItemAnchor<
    IEnumerable<TRow>,
    TEnv,
    IAnd<IStreamableBinding<TRow>, TFormat>,
    TMedium
  > Streamable<TRow, TEnv, TFormat, TMedium>(
    this ItemAnchor<IEnumerable<TRow>, TEnv, TFormat, TMedium> item
  )
    where TRow : notnull
    where TFormat : class
    where TMedium : class
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.With<IAnd<IStreamableBinding<TRow>, TFormat>, TMedium>(
      ItemCapability.Streamable,
      f => f.Right,
      m => m,
      (f, _) => new CapabilityEvidence.Streamable<TRow>(f.Left)
    );
  }

  /// <inheritdoc cref="Streamable{TRow, TEnv, TFormat, TMedium}"/>
  public static ItemAnchor<
    IEnumerable<TRow>,
    TEnv,
    IAnd<IStreamableBinding<TRow>, object>,
    object
  > Streamable<TRow, TEnv>(this ItemAnchor<IEnumerable<TRow>, TEnv> item)
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.Streamable).Streamable();
  }

  /// <summary>
  /// Opt into streaming writes: every binding's format half must stream
  /// writes (<see cref="IStreamingSinkBinding{TRow}"/>) and its medium half
  /// must be writable (<see cref="IWritableMedium"/>).
  /// </summary>
  public static ItemAnchor<
    IEnumerable<TRow>,
    TEnv,
    IAnd<IStreamingSinkBinding<TRow>, TFormat>,
    IAnd<IWritableMedium, TMedium>
  > StreamingSink<TRow, TEnv, TFormat, TMedium>(
    this ItemAnchor<IEnumerable<TRow>, TEnv, TFormat, TMedium> item
  )
    where TRow : notnull
    where TFormat : class
    where TMedium : class
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.With<IAnd<IStreamingSinkBinding<TRow>, TFormat>, IAnd<IWritableMedium, TMedium>>(
      ItemCapability.StreamingSink,
      f => f.Right,
      m => m.Right,
      (f, _) => new CapabilityEvidence.StreamingSink<TRow>(f.Left)
    );
  }

  /// <inheritdoc cref="StreamingSink{TRow, TEnv, TFormat, TMedium}"/>
  public static ItemAnchor<
    IEnumerable<TRow>,
    TEnv,
    IAnd<IStreamingSinkBinding<TRow>, object>,
    IAnd<IWritableMedium, object>
  > StreamingSink<TRow, TEnv>(this ItemAnchor<IEnumerable<TRow>, TEnv> item)
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.StreamingSink).StreamingSink();
  }

  /// <inheritdoc cref="ItemAnchor{T, TEnv, TFormat, TMedium}.Staged()"/>
  public static ItemAnchor<T, TEnv, object, IAnd<IStageableBinding, object>> Staged<T, TEnv>(
    this ItemAnchor<T, TEnv> item
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.Staged).Staged();
  }

  /// <inheritdoc cref="ItemAnchor{T, TEnv, TFormat, TMedium}.Persistent"/>
  public static ItemAnchor<T, TEnv, object, IAnd<IPersistentMedium, object>> Persistent<T, TEnv>(
    this ItemAnchor<T, TEnv> item
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.Persistent).Persistent();
  }

  /// <inheritdoc cref="ItemAnchor{T, TEnv, TFormat, TMedium}.Transient"/>
  public static ItemAnchor<T, TEnv, object, IAnd<IDeletableBinding, object>> Transient<T, TEnv>(
    this ItemAnchor<T, TEnv> item
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.Transient).Transient();
  }

  /// <inheritdoc cref="ItemAnchor{T, TEnv, TFormat, TMedium}.ByteAddressable"/>
  public static ItemAnchor<T, TEnv, object, IAnd<IByteAddressableBinding, object>> ByteAddressable<
    T,
    TEnv
  >(this ItemAnchor<T, TEnv> item)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.ByteAddressable).ByteAddressable();
  }

  /// <inheritdoc cref="ItemAnchor{T, TEnv, TFormat, TMedium}.BulkExportable"/>
  public static ItemAnchor<T, TEnv, object, IAnd<IBulkExportBinding, object>> BulkExportable<
    T,
    TEnv
  >(this ItemAnchor<T, TEnv> item)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.BulkExportable).BulkExportable();
  }

  /// <inheritdoc cref="ItemAnchor{T, TEnv, TFormat, TMedium}.BulkImportable"/>
  public static ItemAnchor<T, TEnv, object, IAnd<IBulkImportBinding, object>> BulkImportable<
    T,
    TEnv
  >(this ItemAnchor<T, TEnv> item)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.Requiring(ItemCapability.BulkImportable).BulkImportable();
  }
}

/// <summary>The names of the capabilities an item can opt into.</summary>
public static class ItemCapability
{
  /// <summary><c>.Streamable()</c>: streaming reads, the <c>.AsStream()</c> view.</summary>
  public const string Streamable = "Streamable";

  /// <summary><c>.StreamingSink()</c>: streaming writes.</summary>
  public const string StreamingSink = "StreamingSink";

  /// <summary><c>.Staged()</c>: a staging item, the <c>.Staging()</c> view.</summary>
  public const string Staged = "Staged";

  /// <summary><c>.ByteAddressable()</c>: where the bytes live, for an engine's in-place reads and writes.</summary>
  public const string ByteAddressable = "ByteAddressable";

  /// <summary><c>.BulkExportable()</c>: a native bulk export, for an in-place transfer's source.</summary>
  public const string BulkExportable = "BulkExportable";

  /// <summary><c>.BulkImportable()</c>: a native bulk import, for an in-place transfer's target.</summary>
  public const string BulkImportable = "BulkImportable";

  /// <summary><c>.Persistent()</c>: data that outlives the run, in every environment.</summary>
  public const string Persistent = "Persistent";

  /// <summary><c>.Transient()</c>: data Core deletes after a run that succeeds.</summary>
  public const string Transient = "Transient";

  /// <summary>The opt-ins that give an item its in-place view, <c>.InPlace()</c>.</summary>
  public static IReadOnlyList<string> InPlace { get; } =
    [ByteAddressable, BulkExportable, BulkImportable];
}

/// <summary>
/// The typed proof a declared item keeps of one capability: the half that
/// carries it, as its capability interface, ready to build the view.
/// </summary>
internal abstract record CapabilityEvidence
{
  private CapabilityEvidence() { }

  /// <summary>The capability's name (<see cref="ItemCapability"/>).</summary>
  public abstract string Capability { get; }

  /// <summary>Build the capability's view for the resolved binding.</summary>
  public abstract object Create(BindingContext context);

  public sealed record Streamable<TRow>(IStreamableBinding<TRow> Source) : CapabilityEvidence
    where TRow : notnull
  {
    public override string Capability => ItemCapability.Streamable;

    public override object Create(BindingContext context) => Source.CreateStreamingView(context);
  }

  public sealed record StreamingSink<TRow>(IStreamingSinkBinding<TRow> Source) : CapabilityEvidence
    where TRow : notnull
  {
    public override string Capability => ItemCapability.StreamingSink;

    public override object Create(BindingContext context) => Source.CreateStreamingSink(context);
  }

  public sealed record Staged(IStageableBinding Source) : CapabilityEvidence
  {
    public override string Capability => ItemCapability.Staged;

    // The staging item is built from the whole binding, not from this half.
    public override object Create(BindingContext context) => Source;
  }

  public sealed record Persistent(IPersistentMedium Source) : CapabilityEvidence
  {
    public override string Capability => ItemCapability.Persistent;

    // A requirement with no view: the medium half itself is the evidence.
    public override object Create(BindingContext context) => Source;
  }

  public sealed record Transient(IDeletableBinding Source) : CapabilityEvidence
  {
    public override string Capability => ItemCapability.Transient;

    public override object Create(BindingContext context) => Source.CreateDelete(context);
  }

  public sealed record ByteAddressable(IByteAddressableBinding Source, ByteEncoding Encoding)
    : CapabilityEvidence
  {
    public override string Capability => ItemCapability.ByteAddressable;

    public override object Create(BindingContext context) =>
      new AddressedBytes(Source.CreateByteLocation(context), Encoding);
  }

  /// <summary>
  /// How <paramref name="formatHalf"/> encodes its bytes: what it declares,
  /// or <see cref="ByteEncoding.Opaque"/> when it declares nothing (a binding
  /// that derives from neither <c>FileFormat</c> nor <c>StoreBinding</c>).
  /// </summary>
  public static ByteEncoding EncodingOf(object formatHalf) =>
    formatHalf is IDeclaresByteEncoding declared
      ? declared.ByteEncoding
      : new ByteEncoding.Opaque("undeclared");

  public sealed record BulkExportable(IBulkExportBinding Source) : CapabilityEvidence
  {
    public override string Capability => ItemCapability.BulkExportable;

    public override object Create(BindingContext context) => Source.CreateBulkExport(context);
  }

  public sealed record BulkImportable(IBulkImportBinding Source) : CapabilityEvidence
  {
    public override string Capability => ItemCapability.BulkImportable;

    public override object Create(BindingContext context) => Source.CreateBulkImport(context);
  }
}

/// <summary>
/// The view <c>.ByteAddressable()</c> builds: where the item's bytes live, and
/// how they are encoded.
/// </summary>
internal sealed record AddressedBytes(ISupportsByteLocation Locator, ByteEncoding Encoding);

/// <summary>
/// What Core reads about a declared item's evidence without knowing its type:
/// the views its declaration opted into, and the constraints that withhold
/// them. Only a catalog's own items have it; an <see cref="IItem"/> of any
/// other kind has no capabilities, whatever interfaces it implements.
/// </summary>
internal interface IDeclaredItem
{
  /// <summary>The views the declaration opted into, for the selected environment.</summary>
  ItemCapabilities Capabilities { get; }

  /// <summary><c>false</c> when the item is declared <c>.WriteOnly()</c>.</summary>
  bool PermitsRead { get; }

  /// <summary><c>false</c> when the item is declared <c>.ReadOnly()</c>.</summary>
  bool PermitsWrite { get; }

  /// <summary>The effective binding, as <c>catalog list</c> shows it; <c>null</c> when unknown.</summary>
  BindingListing? Binding { get; }
}

/// <summary>
/// The views a declared item's capabilities built, by capability name.
/// </summary>
internal sealed class ItemCapabilities
{
  private readonly ImmutableDictionary<string, object> _views;

  public static ItemCapabilities None { get; } = new([], ImmutableDictionary<string, object>.Empty);

  private ItemCapabilities(IReadOnlyList<string> names, ImmutableDictionary<string, object> views)
  {
    Names = names;
    _views = views;
  }

  /// <summary>The capabilities, in opt-in order.</summary>
  public IReadOnlyList<string> Names { get; }

  /// <summary>The view <paramref name="capability"/> built, or <c>null</c>.</summary>
  public TView? Get<TView>(string capability)
    where TView : class => _views.TryGetValue(capability, out var view) ? view as TView : null;

  /// <summary>Build every view from <paramref name="evidence"/>.</summary>
  public static ItemCapabilities From(
    IReadOnlyList<CapabilityEvidence> evidence,
    BindingContext context
  ) =>
    evidence.Count == 0
      ? None
      : new(
        evidence.Select(e => e.Capability).ToList(),
        evidence.ToImmutableDictionary(e => e.Capability, e => e.Create(context))
      );
}
