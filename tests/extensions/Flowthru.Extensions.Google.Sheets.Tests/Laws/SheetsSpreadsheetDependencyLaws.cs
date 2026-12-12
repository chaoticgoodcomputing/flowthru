using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Sheets;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="SheetsSpreadsheetDependency"/>.</summary>
[LawsSubject(typeof(SheetsSpreadsheetDependency))]
[TestFixture]
public class SheetsSpreadsheetDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new SheetsSpreadsheetDependency("laws-sheet", WriteCapacity: 2, ReadCapacity: 4);

  protected override IExtensionServiceDependency? CreateOtherResource() =>
    new SheetsSpreadsheetDependency("other-sheet", WriteCapacity: 2, ReadCapacity: 4);
}

/// <summary>
/// Runs <see cref="ICapacityConstrainableLaws"/> against <see cref="SheetsSpreadsheetDependency"/>,
/// read through <see cref="SheetsSpreadsheetProfileContributor"/>.
/// </summary>
[LawsSubject(typeof(SheetsSpreadsheetDependency))]
[TestFixture]
public class SheetsSpreadsheetDependencyCapacityLaws : ICapacityConstrainableLaws
{
  protected override ICapacityConstrainable CreateDependency() =>
    new SheetsSpreadsheetDependency("laws-sheet", WriteCapacity: 2, ReadCapacity: 4);

  protected override ServiceProfile ProfileOf(IExtensionServiceDependency dependency) =>
    new SheetsSpreadsheetProfileContributor().Contribute(
      new ServiceDependency.External(dependency)
    )!;
}

/// <summary>Runs <see cref="IServiceProfileContributorLaws"/> against <see cref="SheetsSpreadsheetProfileContributor"/>.</summary>
[LawsSubject(typeof(SheetsSpreadsheetProfileContributor))]
[TestFixture]
public class SheetsSpreadsheetProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new SheetsSpreadsheetProfileContributor();

  protected override ServiceDependency OwnDependency() =>
    new ServiceDependency.External(
      new SheetsSpreadsheetDependency("laws-sheet", WriteCapacity: 2, ReadCapacity: 4)
    );
}
