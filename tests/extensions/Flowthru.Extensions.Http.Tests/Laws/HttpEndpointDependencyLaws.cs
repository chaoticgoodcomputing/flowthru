using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Http;

namespace Flowthru.Extensions.Http.Tests.Laws;

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="HttpEndpointDependency"/>.</summary>
[LawsSubject(typeof(HttpEndpointDependency))]
[TestFixture]
public class HttpEndpointDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new HttpEndpointDependency("api.example.com:443", MaxConcurrency: 4);

  protected override IExtensionServiceDependency? CreateOtherResource() =>
    new HttpEndpointDependency("other.example.com:443", MaxConcurrency: 4);
}

/// <summary>
/// Runs <see cref="ICapacityConstrainableLaws"/> against <see cref="HttpEndpointDependency"/>,
/// read through <see cref="HttpEndpointProfileContributor"/>.
/// </summary>
[LawsSubject(typeof(HttpEndpointDependency))]
[TestFixture]
public class HttpEndpointDependencyCapacityLaws : ICapacityConstrainableLaws
{
  protected override ICapacityConstrainable CreateDependency() =>
    new HttpEndpointDependency("api.example.com:443", MaxConcurrency: 4);

  protected override ServiceProfile ProfileOf(IExtensionServiceDependency dependency) =>
    new HttpEndpointProfileContributor().Contribute(new ServiceDependency.External(dependency))!;
}

/// <summary>Runs <see cref="IServiceProfileContributorLaws"/> against <see cref="HttpEndpointProfileContributor"/>.</summary>
[LawsSubject(typeof(HttpEndpointProfileContributor))]
[TestFixture]
public class HttpEndpointProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new HttpEndpointProfileContributor();

  protected override ServiceDependency OwnDependency() =>
    new ServiceDependency.External(
      new HttpEndpointDependency("api.example.com:443", MaxConcurrency: 4)
    );
}
