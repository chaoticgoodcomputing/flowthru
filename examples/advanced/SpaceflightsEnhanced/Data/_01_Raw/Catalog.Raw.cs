using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Data._01_Raw.Schemas;
using SpaceflightsEnhanced.Data._03_Primary.Schemas;

namespace SpaceflightsEnhanced.Data;

public partial class Catalog
{
  /// <summary>Raw company data from CSV file.</summary>
  public IItem<IEnumerable<CompanyRawSchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanyRawSchema>>("RawCompanies")
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv"))
    );

  /// <summary>Raw review data from CSV file.</summary>
  public IItem<IEnumerable<ReviewRawSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewRawSchema>>("RawReviews")
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv"))
    );

  /// <summary>Raw shuttle data from Excel file (read-only).</summary>
  public IItem<IEnumerable<ShuttleRawSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleRawSchema>>("RawShuttles")
        .Bind(b => b.Excel().AtPath("_01_Raw/Datasets/shuttles.xlsx").WithSheet("Sheet1"))
    );

  /// <summary>Reference model input table from Kedro pipeline (for validation).</summary>
  public IItem<IEnumerable<KedroModelInputSchema>> KedroModelInputTable =>
    Declare(
      Item.Of<IEnumerable<KedroModelInputSchema>>("KedroModelInputTable")
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/kedro_model_input_table.csv"))
    );
}
