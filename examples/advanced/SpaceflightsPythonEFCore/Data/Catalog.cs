using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SpaceflightsPythonEFCore.Flows.DataScience.Schemas;

namespace SpaceflightsPythonEFCore.Data;

/// <summary>
/// Data catalog for the SpaceflightsPythonEFCore pipeline.
/// Combines EFCore storage (DataProcessing and ModelPredictions) with Python-consumed
/// file and memory entries, plus configuration-bound options records that flow into
/// Python steps as catalog inputs (Phase 9 singleton path).
/// </summary>
public partial class Catalog : CatalogAbstract
{
  private readonly IConfiguration _configuration;

  public Catalog(
    IDbContextFactory<SpaceflightsDbContext> contextFactory,
    IConfiguration configuration
  )
  {
    _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

    // The EFCore items take their context from DI (b.Using<SpaceflightsDbContext>());
    // the factory is only needed here to make sure the SQLite schema exists.
    using var ctx = contextFactory.CreateDbContext();
    ctx.Database.EnsureCreated();
  }

  /// <summary>
  /// Train/test split options sourced from
  /// <c>Flowthru:Flows:DataScience:SplitDataOptions</c>. Flows into the
  /// Python <c>split_data</c> step as a JSON scalar.
  /// </summary>
  // Configuration-backed items have no `.Bind(b => …)` form yet, so this one
  // still uses CreateItem and the FromConfiguration builder.
  public IItem<SplitDataOptions> SplitDataOptions =>
    CreateItem(
      () =>
        Item.Of<SplitDataOptions>("SplitDataOptions")
          .FromConfiguration(_configuration)
          .AtSection("Flowthru:Flows:DataScience:SplitDataOptions")
          .Build()
    );
}
