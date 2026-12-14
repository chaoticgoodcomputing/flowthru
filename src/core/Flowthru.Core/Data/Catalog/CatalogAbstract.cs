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
  private BindingContext? _bindingContext;

  /// <summary>The display label for this catalog instance — defaults to the type name.</summary>
  public string CatalogLabel { get; }

  protected CatalogAbstract(string? catalogLabel = null)
  {
    CatalogLabel = catalogLabel ?? GetType().Name;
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

  /// <summary><c>true</c> once a <see cref="BindingContext"/> is attached.</summary>
  internal bool HasBindingContext => _bindingContext is not null;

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
  /// durable. The binding's medium half must persist
  /// (<see cref="IPersistentMedium"/>), so <c>b.Memory()</c> doesn't compile
  /// here.
  /// </summary>
  /// <example>
  /// <code>
  /// protected override IBinding&lt;RecordedMetadata, object, IPersistentMedium&gt;? BindRecordedMetadata(
  ///   BindingBuilder&lt;RecordedMetadata&gt; b
  /// ) =&gt; b.Json().OnLocal(LocalRoot.Data).At("state/spaceflights-metadata.json");
  /// </code>
  /// </example>
  /// <param name="b">Starts the binding description, as in <c>.Bind(b =&gt; …)</c>.</param>
  protected virtual IBinding<RecordedMetadata, object, IPersistentMedium>? BindRecordedMetadata(
    BindingBuilder<RecordedMetadata> b
  ) => null;

  /// <summary>This catalog's recorded-metadata binding; <c>null</c> for the host's.</summary>
  internal IBinding<RecordedMetadata, object, IPersistentMedium>? RecordedMetadataBinding() =>
    BindRecordedMetadata(BindingBuilder<RecordedMetadata>.Instance);

  /// <summary>
  /// Every item declared so far (read through its property), with the
  /// staging items they declare.
  /// </summary>
  internal IEnumerable<IItem> DeclaredItems =>
    _propertyCache
      .Values.OfType<IItem>()
      .SelectMany(item =>
        item is IWapItem { StagingItem: { } staging } ? new[] { item, staging } : new[] { item }
      );

  /// <summary>
  /// Declare a catalog item from its finished anchor, caching it on first
  /// access. The anchor's binding description
  /// is resolved (configuration overrides, roots) and turned into the live
  /// storage adapter here; an anchor with no <c>.Bind</c> is bound in memory.
  /// </summary>
  /// <example>
  /// <code>
  /// public IItem&lt;IEnumerable&lt;CompanySchema&gt;&gt; Companies =&gt;
  ///   Declare(Item.Of&lt;IEnumerable&lt;CompanySchema&gt;&gt;("Companies")
  ///     .Bind(b =&gt; b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv")));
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
  ///     .Bind(b =&gt; b.Json().OnLocal(LocalRoot.Data).At("orders.json")));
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
            _arms.TryAdd(propertyName, new DeclaredArms(item.Label, item.Arms));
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

  private readonly ConcurrentDictionary<string, DeclaredArms> _arms = new();

  /// <summary>
  /// Every item declared so far (read through its property), with every
  /// environment's binding description, by property name. The arms are the
  /// item's own <c>.Bind</c>, evaluated when asked, whatever binding
  /// replaced it.
  /// </summary>
  internal IReadOnlyList<DeclaredArms> DeclaredArms =>
    _arms.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value).ToList();

  /// <summary>
  /// Bind the item declared by property <paramref name="propertyName"/>
  /// through <paramref name="replacement"/> instead of its own <c>.Bind</c>,
  /// whatever the environment: how FUnit binds an item to a fixture.
  /// The replacement binding ignores configuration overrides and the
  /// context's roots, but reaches the attached context's services and gets the
  /// staging its halves give it, as the item's own binding would. Call before
  /// the property is first read.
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
    var context = new BindingContext(services: _bindingContext?.Services).ForItem(item.Label);
    var (binding, evidence) = item.Resolve(context, replacement.For<T>());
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
      Staging = ItemStaging.Of(binding, context),
    };
  }

  /// <summary>
  /// The environment selected on a <see cref="CatalogAbstract{TEnv}"/>;
  /// <c>null</c> for single-environment catalogs and before selection.
  /// </summary>
  private protected virtual object? SelectedEnvironmentValue => null;

  /// <summary>
  /// The selected environment's case name; <c>null</c> for single-environment
  /// catalogs and before selection.
  /// </summary>
  internal string? SelectedEnvironmentName => SelectedEnvironmentValue?.GetType().Name;

  /// <summary>
  /// <c>true</c> once any item has been declared (and bound), after which the
  /// binding context and the environment can no longer change.
  /// </summary>
  internal bool HasDeclaredItems => !_propertyCache.IsEmpty;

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
    var context = _bindingContext ?? BindingContext.Empty;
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
    var itemContext = context.ForItem(item.Label);
    var adapter = ItemBindingException.Wrap(item.Label, () => binding.CreateAdapter(itemContext));
    var capabilities = ItemBindingException.Wrap(
      item.Label,
      () => CapabilitiesOf(binding, evidence, itemContext)
    );
    var logger = context.Services?.GetService(typeof(ILogger)) as ILogger;
    var staging = item.Traits.Staging is { } declaration
      ? ItemBindingException.Wrap(
        item.Label,
        () => BindStaging(item, declaration, binding, context, logger)
      )
      : null;
    var bound = new Item<T>(
      item.Label,
      adapter,
      item.Checks,
      logger,
      binding.ResourceChecks,
      binding.ServiceDependencies,
      BindingWritability.Traits(binding),
      item.Constraints,
      structuralChecks: binding.StructuralChecks,
      observations: item.Observations,
      // An item with no .Bind lives in memory for the run: nothing is stored
      // before it to probe, and reading it without writing it already fails
      // pre-flight (ImplicitBindingPreFlight).
      builtins: declared is null ? item.Builtins.WithoutDefaults() : item.Builtins
    )
    {
      BoundImplicitly = declared is null,
      BindingListing = BindingListing.Of(
        item.Label,
        binding,
        bindsImplicitly: declared is null,
        context
      ),
      Capabilities = capabilities,
      Staging = ItemStaging.Of(binding, itemContext),
      StagingItem = staging,
      IsTransient = item.Traits.Transient,
    };
    if (staging is not null)
      staging.PublishesTo = bound;
    return bound;
  }

  /// <summary>
  /// The staging item <paramref name="item"/> declares: bound to the binding
  /// it gave (<c>.Staged(b =&gt; …)</c>), or to the one its resolved
  /// <paramref name="binding"/> derives (<c>.Staged()</c>). It carries the
  /// item's checks, which audit what a step writes to it, and nothing else.
  /// </summary>
  private static Item<T> BindStaging<T, TEnv, TAnchor>(
    ItemAnchorBase<T, TEnv, TAnchor> item,
    StagingDeclaration<T> declaration,
    IBinding<T> binding,
    BindingContext context,
    ILogger? logger
  )
    where T : notnull
    where TAnchor : ItemAnchorBase<T, TEnv, TAnchor>
  {
    var label = WapItems.StagingLabel(item.Label);
    var staging = declaration switch
    {
      // A derived local path stays on the item's root.
      StagingDeclaration<T>.Derived => context.Resolve(label, Derive(item.Label, binding)),
      StagingDeclaration<T>.Explicit given => context.Resolve(
        label,
        given.Bind(BindingBuilder<T>.Instance)
          ?? throw new InvalidOperationException(
            $"Item '{item.Label}': the .Staged(…) delegate returned null; return a binding "
              + "description."
          )
      ),
    };
    staging = RequireDeclaredResources(label, staging);
    var stagingContext = context.ForItem(label);
    var capabilities = CapabilitiesOf(staging, item.StagingEvidence(staging), stagingContext);
    return new Item<T>(
      label,
      staging.CreateAdapter(stagingContext),
      item.Checks,
      logger,
      staging.ResourceChecks,
      staging.ServiceDependencies,
      BindingWritability.Traits(staging),
      structuralChecks: staging.StructuralChecks
    )
    {
      BindingListing = BindingListing.Of(label, staging, bindsImplicitly: false, context),
      Capabilities = capabilities,
      Staging = ItemStaging.OfStagingItem(staging, stagingContext),
    };
  }

  /// <summary>
  /// The staging binding <paramref name="binding"/>'s medium half (or store)
  /// derives for the item <paramref name="label"/>.
  /// </summary>
  private static IBinding<T> Derive<T>(string label, IBinding<T> binding)
    where T : notnull
  {
    if (binding is not IBinding<T, object, object> { MediumPart: IStageableBinding stageable })
      throw new InvalidOperationException(
        $"Item '{label}': its {binding.Format} binding can't derive a staging binding. "
          + "Give the staging item's binding with .Staged(b => …) instead of .Staged()."
      );
    var derived =
      stageable.DeriveStaging(new StagingRequest<T>(label, binding))
      ?? throw new InvalidOperationException(
        $"Item '{label}': its {binding.Format} binding derived no staging binding (null)."
      );
    if (
      derived.GetType() == binding.GetType()
      && derived.Values.Count == binding.Values.Count
      && !derived.Values.Except(binding.Values).Any()
    )
      throw new InvalidOperationException(
        $"Item '{label}': its {binding.Format} binding derived a staging binding at the item's "
          + "own place, where a write would be visible. The binding's staging derivation is wrong."
      );
    return derived;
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
