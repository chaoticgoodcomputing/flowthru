using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Gql;

namespace Flowthru.Extensions.GQL.Tests.Laws;

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="GqlEndpointDependency"/>.</summary>
[LawsSubject(typeof(GqlEndpointDependency))]
[TestFixture]
public class GqlEndpointDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new GqlEndpointDependency("https://api.example.com/graphql", MaxConcurrency: 4);

  protected override IExtensionServiceDependency? CreateOtherResource() =>
    new GqlEndpointDependency("https://other.example.com/graphql", MaxConcurrency: 4);
}

/// <summary>
/// Runs <see cref="ICapacityConstrainableLaws"/> against <see cref="GqlEndpointDependency"/>,
/// read through <see cref="GqlEndpointProfileContributor"/>.
/// </summary>
[LawsSubject(typeof(GqlEndpointDependency))]
[TestFixture]
public class GqlEndpointDependencyCapacityLaws : ICapacityConstrainableLaws
{
  protected override ICapacityConstrainable CreateDependency() =>
    new GqlEndpointDependency("https://api.example.com/graphql", MaxConcurrency: 4);

  protected override ServiceProfile ProfileOf(IExtensionServiceDependency dependency) =>
    new GqlEndpointProfileContributor().Contribute(new ServiceDependency.External(dependency))!;
}

/// <summary>Runs <see cref="IServiceProfileContributorLaws"/> against <see cref="GqlEndpointProfileContributor"/>.</summary>
[LawsSubject(typeof(GqlEndpointProfileContributor))]
[TestFixture]
public class GqlEndpointProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new GqlEndpointProfileContributor();

  protected override ServiceDependency OwnDependency() =>
    new ServiceDependency.External(
      new GqlEndpointDependency("https://api.example.com/graphql", MaxConcurrency: 4)
    );
}
