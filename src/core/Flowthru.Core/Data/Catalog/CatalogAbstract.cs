using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Flowthru.Data.Storage;
using Flowthru.State;
using Microsoft.Extensions.Logging;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base class for typed catalog declarations. Properties declared via
/// <see cref="Declare{T, TEnv}"/> are cached on first access so the DAG sees
/// a single <see cref="IItem{T}"/> instance per property — object identity is
/// what makes catalogs usable as DAG vertices.
/// </summary>
public abstract class CatalogAbstract
{
  private readonly ConcurrentDictionary<string, object> _propertyCache = new();
  private IStorageMediumResolver? _resolver;
  private BindingContext? _bindingContext;

  /// <summary>The display label for this catalog instance — defaults to the type name.</summary>
  public string CatalogLabel { get; }

  protected CatalogAbstract(string? catalogLabel = null)
    : this(catalogLabel, resolver: null) { }

  /// <summary>
  /// Construct a catalog with an explicit
  /// <see cref="IStorageMediumResolver"/>, used to resolve non-filesystem
  /// URIs in bindings when the host attaches none. When
  /// <paramref name="resolver"/> is <c>null</c>, bindings fall back to
  /// <see cref="StorageMediumResolver.Filesystem"/>.
  /// </summary>
  protected CatalogAbstract(string? catalogLabel, IStorageMediumResolver? resolver)
  {
    CatalogLabel = catalogLabel ?? GetType().Name;
    _resolver = resolver;
  }

  /// <summary>
  /// Construct a catalog with an explicit
  /// <see cref="IStorageMediumResolver"/>; label defaults to the
  /// concrete type's name.
  /// </summary>
  protected CatalogAbstract(IStorageMediumResolver? resolver)
    : this(catalogLabel: null, resolver) { }

  /// <summary>
  /// The storage-medium resolver this catalog's bindings resolve
  /// non-filesystem URIs with. May be <c>null</c>, in which case bindings
  /// fall back to <see cref="StorageMediumResolver.Filesystem"/>.
  /// </summary>
  public IStorageMediumResolver? Resolver => _resolver;

  /// <summary>
  /// Install an <see cref="IStorageMediumResolver"/> on this catalog
  /// after construction. Used by the hosting layer to attach the
  /// DI-resolved resolver to catalogs whose user-supplied constructor
  /// did not thread one through. Idempotent — re-setting the same
  /// resolver is a no-op; replacing a non-null resolver with a
  /// different one is intentionally allowed for advanced scenarios.
  /// </summary>
  internal void AttachResolver(IStorageMediumResolver? resolver)
  {
    _resolver = resolver;
  }

  /// <summary>
  /// Install the <see cref="BindingContext"/> that <see cref="Declare{T, TEnv}"/>
  /// resolves binding descriptions against. Called by the hosting layer when
  /// the catalog is resolved from DI, before any item is declared.
  /// </summary>
  internal void AttachBindingContext(BindingContext context)
  {
    _bindingContext = context ?? throw new ArgumentNullException(nameof(context));
  }

  /// <summary>
  /// <c>true</c> once any item has been declared (and bound), after which the
  /// binding context can no longer change.
  /// </summary>
  internal bool HasBoundItems => !_propertyCache.IsEmpty;

  /// <summary>
  /// When <c>true</c>, every item must declare a binding with <c>.Bind(…)</c>;
  /// an item without one fails when declared instead of getting the implicit
  /// in-memory binding. Defaults to <c>false</c>. Analyzer FT1410 reports an
  /// unbound item at build time; this throw is the backstop for anchors it
  /// can't see.
  /// </summary>
  protected virtual bool RequireExplicitBindings => false;

  /// <summary>
  /// Where this catalog's recorded metadata lives: durable state Flowthru
  /// records about its items, such as which are marked invalid. Return
  /// <c>null</c> (the default) to share the host's document,
  /// <c>.flowthru/metadata.json</c> unless the host's
  /// <c>UseRecordedMetadataStorage</c> says otherwise. Since <c>.flowthru/</c>
  /// is gitignored cache, a team that wants the state kept binds it somewhere
  /// durable.
  /// </summary>
  /// <example>
  /// <code>
  /// protected override IBinding&lt;RecordedMetadata&gt;? BindRecordedMetadata(
  ///   BindingBuilder&lt;RecordedMetadata&gt; b
  /// ) =&gt; b.Json().AtPath("state/spaceflights-metadata.json");
  /// </code>
  /// </example>
  /// <param name="b">Starts the binding description, as in <c>.Bind(b =&gt; …)</c>.</param>
  protected virtual IBinding<RecordedMetadata>? BindRecordedMetadata(
    BindingBuilder<RecordedMetadata> b
  ) => null;

  /// <summary>This catalog's recorded-metadata binding; <c>null</c> for the host's.</summary>
  internal IBinding<RecordedMetadata>? RecordedMetadataBinding() =>
    BindRecordedMetadata(BindingBuilder<RecordedMetadata>.Instance);

  /// <summary>Every item declared so far (read through its property).</summary>
  internal IEnumerable<IItem> DeclaredItems => _propertyCache.Values.OfType<IItem>();

  /// <summary>
  /// Declare a catalog item from its finished anchor, caching it on first
  /// access. The anchor's binding description
  /// is resolved (configuration overrides, data root) and turned into the live
  /// storage adapter here; an anchor with no <c>.Bind</c> is bound in memory.
  /// </summary>
  /// <example>
  /// <code>
  /// public IItem&lt;IEnumerable&lt;CompanySchema&gt;&gt; Companies =&gt;
  ///   Declare(Item.Of&lt;IEnumerable&lt;CompanySchema&gt;&gt;("Companies")
  ///     .Bind(b =&gt; b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));
  /// </code>
  /// </example>
  protected IItem<T> Declare<T, TEnv>(
    ItemAnchor<T, TEnv> item,
    [CallerMemberName] string propertyName = ""
  )
    where T : notnull => DeclareAnchor(item, propertyName);

  /// <summary>
  /// Declare a catalog item that opted into capabilities
  /// (<c>.Streamable()</c>, <c>.Staged()</c>, …). Its binding's capability
  /// views (<c>.AsStream()</c>, …) are built for the selected environment and
  /// kept on the item.
  /// </summary>
  /// <example>
  /// <code>
  /// public IItem&lt;IEnumerable&lt;Order&gt;&gt; Orders =&gt;
  ///   Declare(Item.Of&lt;IEnumerable&lt;Order&gt;&gt;("Orders")
  ///     .Streamable()
  ///     .Bind(b =&gt; b.Json().AtPath("orders.json")));
  /// </code>
  /// </example>
  protected IItem<T> Declare<T, TEnv, TFormat, TMedium>(
    ItemAnchor<T, TEnv, TFormat, TMedium> item,
    [CallerMemberName] string propertyName = ""
  )
    where T : notnull
    where TFormat : class
    where TMedium : class => DeclareAnchor(item, propertyName);

  private IItem<T> DeclareAnchor<T, TEnv, TAnchor>(
    ItemAnchorBase<T, TEnv, TAnchor> item,
    string propertyName
  )
    where T : notnull
    where TAnchor : ItemAnchorBase<T, TEnv, TAnchor>
  {
    ArgumentNullException.ThrowIfNull(item);
    try
    {
      return (IItem<T>)
        _propertyCache.GetOrAdd(
          propertyName,
          _ =>
          {
            var bound = _replacedBindings.TryGetValue(propertyName, out var replacement)
              ? BindReplaced(item, replacement)
              : Bind(item);
            CatalogItemMetadata.AttachRegistered(GetType(), propertyName, bound);
            return bound;
          }
        );
    }
    catch (ItemBindingException failure) when (ItemBindingException.TryRecord(failure))
    {
      // The host is collecting every binding failure of a flow: stand in for
      // this item (uncached) so the flow factory reads the rest. The flow
      // built from it is reported, never run.
      return new Item<T>(item.Label, new MemoryStorageAdapter<T>());
    }
  }

  private readonly ConcurrentDictionary<string, IBindingReplacement> _replacedBindings = new();

  /// <summary>
  /// Bind the item declared by property <paramref name="propertyName"/>
  /// through <paramref name="replacement"/> instead of its own <c>.Bind</c>,
  /// whatever the environment: how FUnit binds an item to a fixture.
  /// The replacement binding ignores configuration overrides and the
  /// data root. Call before the property is first read.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item is already declared.</exception>
  internal void ReplaceBinding(string propertyName, IBindingReplacement replacement)
  {
    ArgumentNullException.ThrowIfNull(propertyName);
    ArgumentNullException.ThrowIfNull(replacement);
    if (_propertyCache.ContainsKey(propertyName))
      throw new InvalidOperationException(
        $"Catalog '{CatalogLabel}': item '{propertyName}' is already declared, so its "
          + "binding can no longer be replaced."
      );
    _replacedBindings[propertyName] = replacement;
  }

  private Item<T> BindReplaced<T, TEnv, TAnchor>(
    ItemAnchorBase<T, TEnv, TAnchor> item,
    IBindingReplacement replacement
  )
    where T : notnull
    where TAnchor : ItemAnchorBase<T, TEnv, TAnchor>
  {
    var context = new BindingContext(resolver: _resolver).ForItem(item.Label);
    var (binding, evidence) = item.Resolve(context, replacement.For<T>());
    using var _scope = StorageMediumResolver.PushAmbient(_resolver);
    return new Item<T>(
      item.Label,
      binding.CreateAdapter(context),
      item.Checks,
      logger: null,
      structuralChecks: binding.StructuralChecks,
      observations: item.Observations,
      builtins: item.Builtins
    )
    {
      Capabilities = CapabilitiesOf(binding, evidence, context),
    };
  }

  /// <summary>
  /// The environment selected on a <see cref="CatalogAbstract{TEnv}"/>;
  /// <c>null</c> for single-environment catalogs and before selection.
  /// </summary>
  private protected virtual object? SelectedEnvironmentValue => null;

  /// <summary><c>true</c> once any item has been declared (and bound).</summary>
  private protected bool HasDeclaredItems => !_propertyCache.IsEmpty;

  private IItem<T> Bind<T, TEnv, TAnchor>(ItemAnchorBase<T, TEnv, TAnchor> item)
    where T : notnull
    where TAnchor : ItemAnchorBase<T, TEnv, TAnchor>
  {
    var declared = item.Binding;
    if (item.BindsPerEnvironment)
    {
      if (SelectedEnvironmentValue is not TEnv environment)
        throw new InvalidOperationException(
          $"Catalog '{CatalogLabel}': item '{item.Label}' binds per environment, but no "
            + "environment is selected. Register the catalog with "
            + "RegisterCatalog<TCatalog>().SelectEnvironment(…), or call SelectEnvironment(…) "
            + "before declaring items."
        );
      declared = item.BindingFor(environment);
    }
    if (declared is null && RequireExplicitBindings)
    {
      throw new InvalidOperationException(
        $"Catalog '{CatalogLabel}' requires explicit bindings, but item '{item.Label}' "
          + "declares none. Add .Bind(b => …) to its declaration."
      );
    }
    if (declared is null && item.Capabilities.Count > 0)
    {
      throw new InvalidOperationException(
        $"Item '{item.Label}' opts into {string.Join(", ", item.Capabilities)} but declares "
          + "no binding. Add .Bind(b => …) to its declaration."
      );
    }
    var context = _bindingContext ?? new BindingContext(resolver: _resolver);
    var (binding, evidence) = ItemBindingException.Wrap(
      item.Label,
      () =>
      {
        var (resolved, projected) = item.Resolve(
          context,
          declared ?? BindingBuilder<T>.Instance.Memory()
        );
        return (RequireDeclaredResources(item.Label, resolved), projected);
      }
    );
    using var _scope = StorageMediumResolver.PushAmbient(context.Resolver ?? _resolver);
    var itemContext = context.ForItem(item.Label);
    var adapter = ItemBindingException.Wrap(item.Label, () => binding.CreateAdapter(itemContext));
    var capabilities = ItemBindingException.Wrap(
      item.Label,
      () => CapabilitiesOf(binding, evidence, itemContext)
    );
    return new Item<T>(
      item.Label,
      adapter,
      item.Checks,
      context.Services?.GetService(typeof(ILogger)) as ILogger,
      binding.ResourceChecks,
      binding.ServiceDependencies,
      binding.Traits,
      item.Constraints,
      structuralChecks: binding.StructuralChecks,
      observations: item.Observations,
      builtins: item.Builtins
    )
    {
      BoundImplicitly = declared is null,
      Capabilities = capabilities,
    };
  }

  /// <summary>
  /// The views the item's capability evidence builds over the resolved
  /// <paramref name="binding"/>. A file binding's format half gets a context
  /// carrying the binding's live medium.
  /// </summary>
  private static ItemCapabilities CapabilitiesOf<T>(
    IBinding<T> binding,
    IReadOnlyList<CapabilityEvidence> evidence,
    BindingContext context
  )
    where T : notnull =>
    evidence.Count == 0
      ? ItemCapabilities.None
      : ItemCapabilities.From(
        evidence,
        binding is IComposedBinding composed ? composed.WithLiveMedium(context) : context
      );

  /// <summary>
  /// <paramref name="binding"/>, once every resource check it contributes is on
  /// a service it lists. Resource checks are keyed by the services the binding
  /// declares, so a check on a service the binding doesn't name could never be
  /// matched to the items it affects.
  /// </summary>
  private static IBinding<T> RequireDeclaredResources<T>(string label, IBinding<T> binding)
    where T : notnull
  {
    if (
      binding.ResourceChecks.FirstOrDefault(c =>
        !binding.ServiceDependencies.Contains(c.Resource)
      ) is
      { } undeclared
    )
    {
      throw new InvalidOperationException(
        $"Item '{label}': its {binding.Format} binding contributes the resource check "
          + $"\"{undeclared.Label}\" on {undeclared.Resource.DisplayName}, but doesn't list "
          + $"{undeclared.Resource.DisplayName} in its ServiceDependencies."
      );
    }
    return binding;
  }
}
