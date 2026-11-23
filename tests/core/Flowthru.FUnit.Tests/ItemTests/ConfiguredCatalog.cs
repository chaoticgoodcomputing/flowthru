using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using Microsoft.Extensions.Configuration;

namespace Flowthru.FUnit.Tests.ItemTests;

/// <summary>
/// A catalog that takes the host's configuration through its constructor.
/// Item tests construct it with an empty configuration, since they ignore
/// configuration overrides (ADR 0015).
/// </summary>
public partial class ConfiguredCatalog : CatalogAbstract
{
  private readonly IConfiguration _configuration;

  public ConfiguredCatalog(IConfiguration configuration)
  {
    _configuration = configuration;
  }

  public IItem<IEnumerable<Company>> Companies =>
    Declare(
      Item.Of<IEnumerable<Company>>("Companies")
        .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
        .Bind(b => b.Json().AtPath(_configuration["CompaniesPath"] ?? "/nonexistent.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Companies))]
  public class CompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/companies_negative_rating.json")]
    [Fails(label: "rating should not be negative")]
    public void NegativeRating_Fails() { }
  }
#endif
}
