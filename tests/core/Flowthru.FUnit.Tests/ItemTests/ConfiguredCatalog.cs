using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.FUnit.Tests.ItemTests;

/// <summary>
/// A catalog that takes the host's configuration through its constructor.
/// Item tests construct it from the test's services; the configuration there
/// (<see cref="OverridingConfiguration"/>) overrides the item's path, and the
/// fixture still binds, since item tests ignore configuration overrides.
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

/// <summary>
/// Registers a configuration that points every <c>Companies</c> item at a
/// file that doesn't exist. Item tests ignore it: each binds its fixture.
/// </summary>
[FUnitStubContainer]
public static class OverridingConfiguration
{
  public static void Configure(IServiceCollection services)
  {
    services.AddSingleton<IConfiguration>(
      new ConfigurationBuilder()
        .AddInMemoryCollection(
          new Dictionary<string, string?>
          {
            ["Flowthru:Catalog:Companies:Path"] = "/nonexistent-override.json",
          }
        )
        .Build()
    );
  }
}
