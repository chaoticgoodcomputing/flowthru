using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.EFCore;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="EFCoreDatabaseDependency"/>.</summary>
[LawsSubject(typeof(EFCoreDatabaseDependency))]
[TestFixture]
public class EFCoreDatabaseDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new EFCoreDatabaseDependency("laws-identity", "laws", WriteCapacity: 4, ReadCapacity: 8);

  protected override IExtensionServiceDependency? CreateOtherResource() =>
    new EFCoreDatabaseDependency("other-identity", "other", WriteCapacity: 4, ReadCapacity: 8);
}

/// <summary>
/// Runs <see cref="ICapacityConstrainableLaws"/> against <see cref="EFCoreDatabaseDependency"/>,
/// read through <see cref="EFCoreDatabaseProfileContributor"/>.
/// </summary>
[LawsSubject(typeof(EFCoreDatabaseDependency))]
[TestFixture]
public class EFCoreDatabaseDependencyCapacityLaws : ICapacityConstrainableLaws
{
  protected override ICapacityConstrainable CreateDependency() =>
    new EFCoreDatabaseDependency("laws-identity", "laws", WriteCapacity: 4, ReadCapacity: 8);

  protected override ServiceProfile ProfileOf(IExtensionServiceDependency dependency) =>
    new EFCoreDatabaseProfileContributor().Contribute(new ServiceDependency.External(dependency))!;
}

/// <summary>Runs <see cref="IServiceProfileContributorLaws"/> against <see cref="EFCoreDatabaseProfileContributor"/>.</summary>
[LawsSubject(typeof(EFCoreDatabaseProfileContributor))]
[TestFixture]
public class EFCoreDatabaseProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new EFCoreDatabaseProfileContributor();

  protected override ServiceDependency OwnDependency() =>
    new ServiceDependency.External(
      new EFCoreDatabaseDependency("laws-identity", "laws", WriteCapacity: 4, ReadCapacity: 8)
    );
}
