using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Laws;

/// <summary>Runs <see cref="IEnvironmentCatalogLaws"/> against a two-environment catalog.</summary>
[TestFixture]
public class StageCatalogEnvironmentLaws : IEnvironmentCatalogLaws
{
  protected override IEnvironmentCatalog CreateCatalog() =>
    new BindPerEnvironmentTests.StageCatalog();
}

/// <summary>
/// Runs <see cref="IEnvironmentCatalogLaws"/> against a catalog whose
/// environment type can be derived outside it: only its nested records are
/// environments.
/// </summary>
[TestFixture]
public class TierCatalogEnvironmentLaws : IEnvironmentCatalogLaws
{
  private sealed class TierCatalog : CatalogAbstract<Tier> { }

  protected override IEnvironmentCatalog CreateCatalog() => new TierCatalog();
}
