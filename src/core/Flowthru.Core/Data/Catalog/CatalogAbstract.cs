using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Flowthru.Data.Storage;
using Microsoft.Extensions.Logging;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base class for typed catalog declarations. Properties declared via
/// <see cref="CreateItem{T}(Func{IItem{T}}, string)"/> are cached on
/// first access so the DAG sees a single <see cref="IItem{T}"/> instance
/// per property — object identity is what makes catalogs usable as DAG
/// vertices.
/// </summary>
/// <remarks>
/// <para>
/// Per the §3.3 catalog API simplification, the typical authoring shape
/// is the attribute-driven partial property:
/// <code>
/// [JsonItem("Datasets/iris.json")]
/// public partial IItem&lt;IEnumerable&lt;IrisRawSchema&gt;&gt; IrisRaw { get; }
/// </code>
/// where the source generator emits the property body. Manual
/// <c>CreateItem(() => …)</c> remains as the fallback for cases the
/// attributes don't cover.
/// </para>
/// <para>
/// <strong>Ambient resolver propagation.</strong> When a catalog is
/// constructed with an <see cref="IStorageMediumResolver"/> (the DI
/// container supplies one via the framework's hosting plumbing),
/// <see cref="CreateItem{T}"/> pushes it onto
/// <see cref="StorageMediumResolver.Current"/> for the duration of the
/// factory call. Format builders (<c>JsonSingletonBuilder</c>,
/// <c>JsonArrayBuilder</c>, <c>CsvBuilder</c>, etc.) consult that slot
/// when no explicit <c>.WithResolver(...)</c> is supplied — the net
/// effect is that <c>Item.Of&lt;T&gt;().Json().AtPath("https://…")</c>
/// works without ceremony as soon as <c>UseHttp()</c> is registered on
/// the host.
/// </para>
/// </remarks>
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
  /// <see cref="IStorageMediumResolver"/>. Item factories invoked
  /// through <see cref="CreateItem{T}"/> observe this resolver on the
  /// ambient <see cref="StorageMediumResolver.Current"/> slot. When
  /// <paramref name="resolver"/> is <c>null</c>, factories fall through
  /// to the existing per-builder defaults
  /// (<see cref="StorageMediumResolver.Filesystem"/>).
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
  /// The storage-medium resolver this catalog publishes via
  /// <see cref="StorageMediumResolver.Current"/> while a factory closure
  /// runs. May be <c>null</c> — in which case the ambient slot is
  /// pushed as <c>null</c> and builders fall back to
  /// <see cref="StorageMediumResolver.Filesystem"/>.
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
  /// Gets or creates a catalog item, caching it on first access. Subsequent
  /// accesses return the same instance, preserving object identity for the
  /// DAG dependency analyzer.
  /// </summary>
  /// <typeparam name="T">The data type stored at this item.</typeparam>
  /// <param name="factory">Factory function called once on first access.</param>
  /// <param name="propertyName">Caller's property name (auto-populated).</param>
  /// <remarks>
  /// The factory closure runs inside a
  /// <see cref="StorageMediumResolver.PushAmbient(IStorageMediumResolver?)"/>
  /// scope carrying this catalog's <see cref="Resolver"/>, so format
  /// builders inside the closure consume it without ceremony.
  /// </remarks>
  protected IItem<T> CreateItem<T>(
    Func<IItem<T>> factory,
    [CallerMemberName] string propertyName = ""
  )
  {
    if (factory is null)
    {
      throw new ArgumentNullException(nameof(factory));
    }
    return (IItem<T>)_propertyCache.GetOrAdd(propertyName, _ =>
    {
      using var _scope = StorageMediumResolver.PushAmbient(_resolver);
      var item = factory();
      CatalogItemMetadata.AttachRegistered(GetType(), propertyName, item);
      return item;
    });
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
  /// When <c>true</c>, every item must declare a binding with <c>.Bind(…)</c>;
  /// an item without one fails when declared instead of getting the implicit
  /// in-memory binding. Defaults to <c>false</c>.
  /// </summary>
  protected virtual bool RequireExplicitBindings => false;

  /// <summary>
  /// Declare a catalog item from its finished anchor, caching it on first
  /// access like <see cref="CreateItem{T}"/>. The anchor's binding description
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
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return (IItem<T>)_propertyCache.GetOrAdd(propertyName, _ =>
    {
      var bound = _replacedBindings.TryGetValue(propertyName, out var replacement)
        ? BindReplaced(item, replacement)
        : Bind(item);
      CatalogItemMetadata.AttachRegistered(GetType(), propertyName, bound);
      return bound;
    });
  }

  private readonly ConcurrentDictionary<string, IBindingReplacement> _replacedBindings = new();

  /// <summary>
  /// Bind the item declared by property <paramref name="propertyName"/>
  /// through <paramref name="replacement"/> instead of its own <c>.Bind</c>,
  /// whatever the environment: how FUnit binds an item to a fixture (ADR
  /// 0015). The replacement binding ignores configuration overrides and the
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

  private Item<T> BindReplaced<T, TEnv>(ItemAnchor<T, TEnv> item, IBindingReplacement replacement)
    where T : notnull
  {
    var context = new BindingContext(resolver: _resolver).ForItem(item.Label);
    var binding = replacement.For<T>();
    using var _scope = StorageMediumResolver.PushAmbient(_resolver);
    return new Item<T>(item.Label, binding.CreateAdapter(context), item.Checks, logger: null);
  }

  /// <summary>
  /// The environment selected on a <see cref="CatalogAbstract{TEnv}"/>;
  /// <c>null</c> for single-environment catalogs and before selection.
  /// </summary>
  private protected virtual object? SelectedEnvironmentValue => null;

  /// <summary><c>true</c> once any item has been declared (and bound).</summary>
  private protected bool HasDeclaredItems => !_propertyCache.IsEmpty;

  private IItem<T> Bind<T, TEnv>(ItemAnchor<T, TEnv> item)
    where T : notnull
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
    var context = _bindingContext ?? new BindingContext(resolver: _resolver);
    var binding = context.Resolve(item.Label, declared ?? BindingBuilder<T>.Instance.Memory());
    // Resource checks are keyed by the services the binding declares, so a
    // check on a service the binding doesn't name could never be matched to
    // the items it affects (ADR 0012).
    if (
      binding.ResourceChecks.FirstOrDefault(c =>
        !binding.ServiceDependencies.Contains(c.Resource)
      ) is { } undeclared
    )
    {
      throw new InvalidOperationException(
        $"Item '{item.Label}': its {binding.Format} binding contributes the resource check "
          + $"\"{undeclared.Label}\" on {undeclared.Resource.DisplayName}, but doesn't list "
          + $"{undeclared.Resource.DisplayName} in its ServiceDependencies."
      );
    }
    using var _scope = StorageMediumResolver.PushAmbient(context.Resolver ?? _resolver);
    return new Item<T>(
      item.Label,
      binding.CreateAdapter(context.ForItem(item.Label)),
      item.Checks,
      context.Services?.GetService(typeof(ILogger)) as ILogger,
      binding.ResourceChecks,
      binding.ServiceDependencies,
      binding.Traits,
      item.Constraints
    );
  }

  /// <summary>
  /// Optional managed resource owned by this catalog. The runtime
  /// acquires the resource before flow execution and releases it
  /// LIFO afterwards (across every registered catalog). Default
  /// returns <c>null</c> — most catalogs hold no managed resources
  /// (in-memory items, JSON files, etc., do not need acquire/release).
  /// </summary>
  /// <remarks>
  /// <para>
  /// Override when a catalog wraps a connection, transaction, or
  /// other handle that needs lifecycle management — e.g., a Postgres
  /// catalog opens a pooled connection in acquire, returns it to the
  /// pool in release. <see cref="FlowResource{TScope}"/> bundles the
  /// pair so a catalog cannot publish acquire without release.
  /// </para>
  /// <para>
  /// Resources acquire <em>before</em> pre-flight runs so probes can
  /// exercise the live handle; they release <em>after</em> post-run
  /// metadata. On failure the release closure receives the body's
  /// <see cref="RuntimeError"/> so it can apply policies like
  /// "preserve on failure."
  /// </para>
  /// </remarks>
  public virtual IFlowResource? Resource => null;
}
