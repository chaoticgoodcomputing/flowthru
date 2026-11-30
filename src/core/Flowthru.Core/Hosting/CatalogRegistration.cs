using Flowthru.Data.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Hosting;

/// <summary>
/// A catalog registered with
/// <see cref="CatalogRegistrationExtensions.RegisterCatalog{TCatalog}(IFlowthruBuilder)"/>.
/// Environment-aware catalogs select their environment on it with
/// <see cref="CatalogRegistrationExtensions.SelectEnvironment{TCatalog}"/>.
/// </summary>
/// <typeparam name="TCatalog">The catalog type.</typeparam>
public sealed class CatalogRegistration<TCatalog>
  where TCatalog : class
{
  internal CatalogRegistration(IFlowthruBuilder builder)
  {
    Builder = builder;
  }

  /// <summary>The builder the catalog was registered on.</summary>
  public IFlowthruBuilder Builder { get; }

  /// <summary>
  /// The environment name selected for the catalog, or <c>null</c> when none
  /// was selected.
  /// </summary>
  public string? EnvironmentName { get; internal set; }
}

/// <summary>Catalog registration by type, with environment selection.</summary>
public static class CatalogRegistrationExtensions
{
  /// <summary>
  /// Register <typeparamref name="TCatalog"/> as a singleton, constructed
  /// from DI (its constructor parameters are resolved as services).
  /// </summary>
  public static CatalogRegistration<TCatalog> RegisterCatalog<TCatalog>(
    this IFlowthruBuilder builder
  )
    where TCatalog : class
  {
    ArgumentNullException.ThrowIfNull(builder);
    var registration = new CatalogRegistration<TCatalog>(builder);
    builder.RegisterCatalog(sp =>
    {
      var catalog = ActivatorUtilities.CreateInstance<TCatalog>(sp);
      if (registration.EnvironmentName is { } name)
      {
        ((IEnvironmentCatalog)catalog).SelectEnvironment(name);
      }
      return catalog;
    });
    return registration;
  }

  /// <summary>
  /// Select the environment the catalog binds its items in, by case name
  /// (ignoring case); usually <see cref="FlowthruEnvironment.Resolve(IReadOnlyList{string})"/>.
  /// A name that matches no case fails when the catalog is resolved, listing
  /// the valid names.
  /// </summary>
  public static CatalogRegistration<TCatalog> SelectEnvironment<TCatalog>(
    this CatalogRegistration<TCatalog> registration,
    string environmentName
  )
    where TCatalog : class, IEnvironmentCatalog
  {
    ArgumentNullException.ThrowIfNull(registration);
    ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
    registration.EnvironmentName = environmentName;
    return registration;
  }
}
