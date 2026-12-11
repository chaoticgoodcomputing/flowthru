namespace Flowthru.Data.Catalog;

/// <summary>
/// Ways to give catalogs and items built outside a host what a registered
/// catalog gets from it: a <see cref="BindingContext"/> (data root, services,
/// configuration) and declared checks.
/// </summary>
public static class HandBuiltCatalogExtensions
{
  /// <summary>
  /// Give a catalog constructed outside DI the <see cref="BindingContext"/> its
  /// items bind against: relative paths resolve against
  /// <see cref="BindingContext.DataRoot"/>, <c>b.Using&lt;TService&gt;()</c>
  /// bindings take their service from <see cref="BindingContext.Services"/>,
  /// and <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> overrides come from
  /// <see cref="BindingContext.Configuration"/>. A catalog registered with
  /// <c>RegisterCatalog&lt;TCatalog&gt;()</c> gets the host's context and
  /// doesn't need this.
  /// </summary>
  /// <example>
  /// <code>
  /// var shard = new CountryShardCatalog("France")
  ///   .WithBindingContext(new BindingContext(dataRoot: dataPath));
  /// </code>
  /// </example>
  /// <param name="catalog">The hand-built catalog.</param>
  /// <param name="context">
  /// What its items bind against. When it names no
  /// <see cref="BindingContext.Resolver"/>, the catalog's own resolver is used.
  /// </param>
  /// <returns><paramref name="catalog"/>, for chaining.</returns>
  /// <exception cref="InvalidOperationException">
  /// An item of <paramref name="catalog"/> was already declared (and bound).
  /// </exception>
  public static TCatalog WithBindingContext<TCatalog>(this TCatalog catalog, BindingContext context)
    where TCatalog : CatalogAbstract
  {
    ArgumentNullException.ThrowIfNull(catalog);
    ArgumentNullException.ThrowIfNull(context);
    if (catalog.HasDeclaredItems)
    {
      throw new InvalidOperationException(
        $"Catalog '{catalog.CatalogLabel}': an item is already declared, so its binding "
          + "context can no longer change. Call WithBindingContext(…) before reading any item."
      );
    }
    catalog.AttachBindingContext(
      context.Resolver is null && catalog.Resolver is not null
        ? new BindingContext(
          context.Configuration,
          context.DataRoot,
          context.Services,
          catalog.Resolver
        )
        : context
    );
    return catalog;
  }

  /// <summary>
  /// Declare checks on a catalog-free item (one from <see cref="ItemFactory"/>
  /// or <c>new Item&lt;T&gt;(…)</c>) with the anchor's check surface: built-ins
  /// (<c>.CheckExists()</c>, <c>.CheckConformsToSchema()</c>,
  /// <c>.CheckEveryRowDeserializes()</c>, <c>.CheckWriteTarget()</c>), value
  /// and row checks, observations and constraints. Returns a new item over the
  /// same storage adapter; <paramref name="item"/> is unchanged.
  /// </summary>
  /// <example>
  /// <code>
  /// var raw = ItemFactory.Enumerable.Csv&lt;CompanyRow&gt;("Companies", path)
  ///   .WithChecks(c =&gt; c.CheckExists().CheckConformsToSchema());
  /// </code>
  /// </example>
  /// <param name="item">A catalog-free item.</param>
  /// <param name="declare">
  /// Declares the checks on <c>c</c>, an anchor labelled like the item. It may
  /// not bind: the item already has its storage.
  /// </param>
  /// <exception cref="ArgumentException">
  /// <paramref name="item"/> isn't an <see cref="Item{T}"/> (a derived view
  /// such as <c>AsStream()</c>).
  /// </exception>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="declare"/> returned <c>null</c> or declared a binding.
  /// </exception>
  public static IItem<T> WithChecks<T>(
    this IItem<T> item,
    Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> declare
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    ArgumentNullException.ThrowIfNull(declare);
    if (item is not Item<T> source)
    {
      throw new ArgumentException(
        $"WithChecks(…) needs an item built by ItemFactory or new Item<T>(…); item "
          + $"'{item.Label}' is a {item.GetType().Name}. Declare checks before deriving views.",
        nameof(item)
      );
    }
    var declared =
      declare(new ItemAnchor<T, SingleEnvironment>(source.Label))
      ?? throw new InvalidOperationException(
        $"Item '{source.Label}': the WithChecks delegate returned null; return the anchor."
      );
    if (declared.Binding is not null || declared.BindsPerEnvironment)
    {
      throw new InvalidOperationException(
        $"Item '{source.Label}': WithChecks(…) declares checks only, but the delegate called "
          + ".Bind(…). The item already has its storage; remove the .Bind."
      );
    }

    var checks = source.Checks;
    foreach (var check in declared.Checks)
      checks = checks.Add(check);
    var builtins = source.Builtins;
    foreach (var builtin in declared.Builtins)
      builtins = builtins.Add(builtin);
    var observations = source.Observations;
    foreach (var observation in declared.Observations)
      observations = observations.Add(observation);
    var constraints = declared.Constraints.IsEmpty
      ? source.Constraints
      : source.Constraints.Then(declared.Constraints.Apply);

    return new Item<T>(
      source.Label,
      source.Storage,
      checks,
      source.Logger,
      source.ResourceChecks,
      source.BindingDependencies,
      source.BindingTraits,
      constraints,
      source.StructuralChecks,
      observations,
      builtins
    )
    {
      Capabilities = source.Capabilities,
    };
  }
}
