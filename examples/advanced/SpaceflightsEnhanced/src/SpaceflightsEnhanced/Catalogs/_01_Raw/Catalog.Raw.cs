using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._01_Raw.Schemas;
using SpaceflightsEnhanced.Catalogs._03_Primary.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Raw company data from CSV file.</summary>
  public IItem<IEnumerable<CompanyRawSchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanyRawSchema>>("RawCompanies")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv"))
    );

  /// <summary>Raw review data from CSV file.</summary>
  public IItem<IEnumerable<ReviewRawSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewRawSchema>>("RawReviews")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/reviews.csv"))
    );

  /// <summary>Raw shuttle data from Excel file (read-only).</summary>
  public IItem<IEnumerable<ShuttleRawSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleRawSchema>>("RawShuttles")
        .CheckConformsToSchema()
        .Bind(b => b.Excel().WithSheet("Sheet1").OnLocal(LocalRoot.Data).At("01_Raw/shuttles.xlsx"))
    );

  /// <summary>Reference model input table from Kedro pipeline (for validation).</summary>
  public IItem<IEnumerable<KedroModelInputSchema>> KedroModelInputTable =>
    Declare(
      Item.Of<IEnumerable<KedroModelInputSchema>>("KedroModelInputTable")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/kedro_model_input_table.csv"))
    );
}
