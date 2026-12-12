using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.S3;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="S3ReadDependency"/>.</summary>
[LawsSubject(typeof(S3ReadDependency))]
[TestFixture]
public class S3ReadDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new S3ReadDependency(ReadCapacity: 4);

  protected override IExtensionServiceDependency? CreateOtherResource() => null;
}

/// <summary>
/// Runs <see cref="ICapacityConstrainableLaws"/> against <see cref="S3ReadDependency"/>,
/// read through <see cref="S3ReadProfileContributor"/>.
/// </summary>
[LawsSubject(typeof(S3ReadDependency))]
[TestFixture]
public class S3ReadDependencyCapacityLaws : ICapacityConstrainableLaws
{
  protected override ICapacityConstrainable CreateDependency() =>
    new S3ReadDependency(ReadCapacity: 4);

  protected override ServiceProfile ProfileOf(IExtensionServiceDependency dependency) =>
    new S3ReadProfileContributor().Contribute(new ServiceDependency.External(dependency))!;
}

/// <summary>Runs <see cref="IServiceProfileContributorLaws"/> against <see cref="S3ReadProfileContributor"/>.</summary>
[LawsSubject(typeof(S3ReadProfileContributor))]
[TestFixture]
public class S3ReadProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new S3ReadProfileContributor();

  protected override ServiceDependency OwnDependency() =>
    new ServiceDependency.External(new S3ReadDependency(ReadCapacity: 4));
}
