namespace Flowthru.Data.Catalog;

/// <summary>
/// Marks a closed set of environments a catalog can run in: an abstract
/// record with a private constructor and nested sealed cases.
/// A catalog over it derives from <see cref="CatalogAbstract{TEnv}"/>, and
/// only anchors over it offer <c>Bind((env, b) =&gt; env switch { … })</c>.
/// </summary>
/// <remarks>
/// <see cref="SingleEnvironment"/> deliberately doesn't implement it, so a
/// two-argument <c>Bind</c> on a single-environment catalog doesn't compile.
/// Cases carry no dependencies: services come from DI through
/// <see cref="BindingBuilder{T}.Using{TService}"/>. A case's type name is the
/// environment name.
/// </remarks>
/// <example>
/// <code>
/// public abstract record Deployment : IClosedEnvironment
/// {
///   private Deployment() { }
///   public sealed record Development : Deployment;
///   public sealed record Production : Deployment;
/// }
/// </code>
/// </example>
public interface IClosedEnvironment { }

/// <summary>
/// The environment-switching <c>Bind</c>, offered only for anchors whose
/// environment is an <see cref="IClosedEnvironment"/>.
/// </summary>
public static class EnvironmentBindingExtensions
{
  /// <summary>
  /// Bind the item per environment. Each arm returns a binding description;
  /// only the selected environment's description becomes a live adapter.
  /// FT0001 fails the build when the switch misses a case.
  /// </summary>
  /// <example>
  /// <code>
  /// .Bind((env, b) =&gt; env switch
  /// {
  ///   Development =&gt; b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/companies.csv"),
  ///   Staging or Production =&gt; b.Using&lt;SpaceflightsDbContext&gt;().EFCoreQuery(),
  /// })
  /// </code>
  /// </example>
  public static ItemAnchor<T, TEnv> Bind<T, TEnv>(
    this ItemAnchor<T, TEnv> item,
    Func<TEnv, BindingBuilder<T>, IBinding<T>> bind
  )
    where T : notnull
    where TEnv : IClosedEnvironment
  {
    ArgumentNullException.ThrowIfNull(item);
    ArgumentNullException.ThrowIfNull(bind);
    item.RequireUnbound();
    // Carry the checks and constraints forward, or one declared before .Bind
    // is dropped.
    return new ItemAnchor<T, TEnv>(
      item.Label,
      binding: null,
      environmentBinding: bind,
      checks: item.Checks,
      constraints: item.Constraints,
      observations: item.Observations,
      builtins: item.Builtins,
      traits: item.Traits
    );
  }

  /// <summary>
  /// Bind the item per environment, to bindings with every capability the
  /// item opted into. An arm whose binding lacks one doesn't compile.
  /// </summary>
  public static ItemAnchor<T, TEnv, TFormat, TMedium> Bind<T, TEnv, TFormat, TMedium>(
    this ItemAnchor<T, TEnv, TFormat, TMedium> item,
    Func<TEnv, BindingBuilder<T>, IBinding<T, TFormat, TMedium>> bind
  )
    where T : notnull
    where TEnv : IClosedEnvironment
    where TFormat : class
    where TMedium : class
  {
    ArgumentNullException.ThrowIfNull(item);
    ArgumentNullException.ThrowIfNull(bind);
    return item.BindPerEnvironment(bind);
  }
}

/// <summary>
/// The <c>Item</c> entry point inside a <see cref="CatalogAbstract{TEnv}"/>:
/// <c>Item.Of&lt;T&gt;(label)</c> there gives an anchor over the catalog's
/// environment type.
/// </summary>
/// <typeparam name="TEnv">The catalog's environment type.</typeparam>
public sealed class EnvironmentItem<TEnv>
  where TEnv : IClosedEnvironment
{
  internal static EnvironmentItem<TEnv> Instance { get; } = new();

  private EnvironmentItem() { }

  /// <summary>
  /// Begin a catalog-item declaration with a label. The type parameter
  /// <typeparamref name="T"/> declares the container type.
  /// </summary>
  public ItemAnchor<T, TEnv> Of<T>(string label)
    where T : notnull => new(label);
}
