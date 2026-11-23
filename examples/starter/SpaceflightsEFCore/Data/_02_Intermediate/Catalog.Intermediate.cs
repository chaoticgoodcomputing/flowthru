using Flowthru.Data.Catalog;
using SpaceflightsEFCore.Data._02_Intermediate.Schemas;

namespace SpaceflightsEFCore.Data;

public partial class Catalog
{
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
      .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreQuery()));

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
      .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreQuery()));
}
