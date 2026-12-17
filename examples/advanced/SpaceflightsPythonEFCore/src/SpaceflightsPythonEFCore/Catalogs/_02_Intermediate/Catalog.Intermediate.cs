using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Intermediate data layer: Preprocessed, strongly-typed shuttle and company data.
/// Written by C# DataProcessing nodes and stored in SQLite via EFCore.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .CheckWriteTarget()
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .CheckWriteTarget()
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );
}
