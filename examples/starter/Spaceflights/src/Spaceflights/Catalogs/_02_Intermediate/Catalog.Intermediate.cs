using Flowthru.Data.Catalog;
using Spaceflights.Catalogs._02_Intermediate.Schemas;

namespace Spaceflights.Catalogs;

public partial class Catalog
{
  /// <summary>Preprocessed company data with validated and strongly-typed fields.</summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .CheckEach(
          condition: c => c.CompanyRating is >= 0m and <= 1m,
          label: "rating should be between 0 and 1"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_companies.parquet")
        )
    );

  /// <summary>Preprocessed shuttle data with validated and strongly-typed fields.</summary>
  #region docs:item-parquet
  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .CheckEach(
          condition: s => s.PassengerCapacity > 0,
          label: "passenger capacity should be positive"
        )
        .CheckEach(condition: s => s.Price >= 0m, label: "price should not be negative")
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_shuttles.parquet")
        )
    );
  #endregion
}
