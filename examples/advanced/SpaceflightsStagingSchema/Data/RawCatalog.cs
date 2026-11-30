using Flowthru.Data.Catalog;
using SpaceflightsStagingSchema.Flows.DataProcessing;

namespace SpaceflightsStagingSchema.Data;

/// <summary>
/// Catalog of raw filesystem inputs (CSV/Excel). No resource lifecycle —
/// these files are external prerequisites supplied by upstream systems.
/// Also exposes <see cref="SeedingOptions"/> bound from configuration so
/// DataProcessing steps can pull the synthetic-row knobs as an ordinary
/// catalog input.
/// </summary>
public partial class RawCatalog : CatalogAbstract
{
  /// <summary>
  /// Synthetic-data seeding options sourced from
  /// <c>Flowthru:Flows:DataProcessing:Seeding</c>.
  /// </summary>
  public IItem<SeedingOptions> SeedingOptions =>
    Declare(
      Item.Of<SeedingOptions>("SeedingOptions")
        .CheckExists()
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataProcessing:Seeding"))
    );
}
