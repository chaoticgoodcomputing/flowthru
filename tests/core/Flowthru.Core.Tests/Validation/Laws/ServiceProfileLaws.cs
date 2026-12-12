using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Validation.Laws;

/// <summary>Runs <see cref="IServiceProfileProviderLaws"/> against <see cref="DefaultServiceProfileProvider"/>.</summary>
[LawsSubject(typeof(DefaultServiceProfileProvider))]
[TestFixture]
public class DefaultServiceProfileProviderLaws : IServiceProfileProviderLaws
{
  protected override IServiceProfileProvider CreateProvider() =>
    new DefaultServiceProfileProvider();

  protected override (ServiceDependency Dependency, ServiceProfile Expected)? Declared() => null;
}

/// <summary>
/// Runs <see cref="IServiceProfileProviderLaws"/> against
/// <see cref="CompositeServiceProfileProvider"/> folding two contributors that
/// both speak for one service: the meet is the lower capacities.
/// </summary>
[LawsSubject(typeof(CompositeServiceProfileProvider))]
[TestFixture]
public class CompositeServiceProfileProviderLaws : IServiceProfileProviderLaws
{
  private sealed class DeclaredService;

  private sealed class Declaring(ServiceProfile profile) : IServiceProfileContributor
  {
    public ServiceProfile? Contribute(ServiceDependency dependency) =>
      dependency is ServiceDependency.CSharp { ServiceType: var t } && t == typeof(DeclaredService)
        ? profile
        : null;
  }

  protected override IServiceProfileProvider CreateProvider() =>
    new CompositeServiceProfileProvider(
      [
        new Declaring(new ServiceProfile { Capacity = 4, ReadCapacity = 2 }),
        new Declaring(new ServiceProfile { Capacity = 3, ReadCapacity = 8 }),
      ]
    );

  protected override (ServiceDependency Dependency, ServiceProfile Expected)? Declared() =>
    (
      ServiceDependency.Of<DeclaredService>(),
      new ServiceProfile { Capacity = 3, ReadCapacity = 2 }
    );
}
