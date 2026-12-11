using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// A service dependency no extension owns: what a contributor or dispatcher
/// sees when another extension's resource passes through it.
/// </summary>
public sealed record ForeignServiceDependency : IExtensionServiceDependency
{
  /// <inheritdoc/>
  public string DagId => "laws-kit-foreign:resource";

  /// <inheritdoc/>
  public string DisplayName => "foreign resource";

  /// <inheritdoc/>
  public string Category => "laws-kit-foreign";

  /// <summary>The same dependency as Core's service-dependency sum.</summary>
  public static ServiceDependency AsServiceDependency() =>
    new ServiceDependency.External(new ForeignServiceDependency());
}
