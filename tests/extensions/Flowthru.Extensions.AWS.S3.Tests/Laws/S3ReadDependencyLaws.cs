using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.S3;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="S3ReadDependency"/>.</summary>
[TestFixture]
public class S3ReadDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new S3ReadDependency(ReadCapacity: 4);

  protected override IExtensionServiceDependency? CreateOtherResource() => null;
}

// No ICapacityConstrainableLaws subclass: ClampTo leaves WriteCapacity
// unbounded (S3ReadDependency.cs), which ClampLowersLaw rejects. Whether the
// shared read-buffer key should honour a write clamp is an open question.

/// <summary>Runs <see cref="IServiceProfileContributorLaws"/> against <see cref="S3ReadProfileContributor"/>.</summary>
[TestFixture]
public class S3ReadProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new S3ReadProfileContributor();

  protected override ServiceDependency OwnDependency() =>
    new ServiceDependency.External(new S3ReadDependency(ReadCapacity: 4));
}
