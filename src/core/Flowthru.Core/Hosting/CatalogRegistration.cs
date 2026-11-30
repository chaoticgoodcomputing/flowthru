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
public sealed class CatalogRegistration<TCatalog> : IEnvironmentSelection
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

  string IEnvironmentSelection.CatalogName => typeof(TCatalog).Name;

  IReadOnlyList<string> IEnvironmentSelection.ValidNames => EnvironmentNamesOf(typeof(TCatalog));

  // The case names of the catalog's environment type, read from the static
  // CatalogAbstract<TEnv>.EnvironmentNames without constructing the catalog.
  private static IReadOnlyList<string> EnvironmentNamesOf(Type catalogType)
  {
    for (var type = catalogType; type is not null; type = type.BaseType)
    {
      if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(CatalogAbstract<>))
      {
        return (IReadOnlyList<string>)
          type.GetProperty(nameof(CatalogAbstract<IClosedEnvironment>.EnvironmentNames))!
            .GetValue(null)!;
      }
    }
    return [];
  }
}

/// <summary>
/// An environment selected for a registered catalog, checked against the
/// catalog's cases before any flow is built (ADR 0011).
/// </summary>
internal interface IEnvironmentSelection
{
  /// <summary>The catalog type's name.</summary>
  string CatalogName { get; }

  /// <summary>The selected environment name, or <c>null</c> when none was selected.</summary>
  string? EnvironmentName { get; }

  /// <summary>The case names the catalog accepts.</summary>
  IReadOnlyList<string> ValidNames { get; }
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
    (builder as FlowthruServiceBuilder)?.AddEnvironmentSelection(registration);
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
  /// A name that matches no case fails pre-flight at every depth with
  /// <see cref="Flowthru.Validation.PreFlight.PreFlightError.UnknownEnvironment"/>
  /// (FT3012), listing the valid names, before any flow is built.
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
