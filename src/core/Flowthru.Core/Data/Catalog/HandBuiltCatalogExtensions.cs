namespace Flowthru.Data.Catalog;

/// <summary>
/// Ways to give a catalog built outside a host what a registered catalog gets
/// from it: a <see cref="BindingContext"/> (roots, services,
/// configuration).
/// </summary>
public static class HandBuiltCatalogExtensions
{
  /// <summary>
  /// Give a catalog constructed outside DI the <see cref="BindingContext"/> its
  /// items bind against: local bindings find their roots in
  /// <see cref="BindingContext.Roots"/>, <c>b.Using&lt;TService&gt;()</c>
  /// bindings take their service from <see cref="BindingContext.Services"/>,
  /// and <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> overrides come from
  /// <see cref="BindingContext.Configuration"/>. A catalog registered with
  /// <c>RegisterCatalog&lt;TCatalog&gt;()</c> gets the host's context and
  /// doesn't need this.
  /// </summary>
  /// <example>
  /// <code>
  /// var shard = new CountryShardCatalog("France")
  ///   .WithBindingContext(new BindingContext().WithRoot(LocalRoot.Data, dataPath));
  /// </code>
  /// </example>
  /// <param name="catalog">The hand-built catalog.</param>
  /// <param name="context">What its items bind against.</param>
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
    catalog.AttachBindingContext(context);
    return catalog;
  }
}
