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
        .CheckEach(
          condition: c => c.CompanyRating is >= 0 and <= 1,
          label: "rating should be between 0 and 1"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .CheckWriteTarget()
        .CheckEach(
          condition: s => s.PassengerCapacity > 0,
          label: "passenger capacity should be positive"
        )
        .CheckEach(condition: s => s.Price >= 0, label: "price should not be negative")
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );
}
